"""Build and publish standalone plugins for the reusable plugin release workflow.

Only the publish command writes to GitHub. All extensions run in read-only jobs.
Uses Python's standard library; plugin builds still require the .NET 10 SDK.
"""

from __future__ import annotations

import hashlib
import base64
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from urllib.error import HTTPError
from urllib.parse import urlparse
from urllib.request import HTTPRedirectHandler, Request, build_opener, urlopen
import xml.etree.ElementTree as ET
import zipfile


class ReleaseError(RuntimeError):
    """Invalid release input or immutable release state."""


VERSION = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\Z")
MIB = 1024 * 1024


def run(*arguments: str, capture: bool = False) -> str:
    try:
        result = subprocess.run(arguments, check=True, text=True, capture_output=capture)
    except subprocess.CalledProcessError as error:
        # Never include arguments: NuGet publishing passes a token as its API key.
        raise ReleaseError(f"{arguments[0]} failed with exit code {error.returncode}.") from None
    return result.stdout.strip() if capture else ""


def local_path(value: str, root: Path | None = None) -> Path:
    root = (root or Path.cwd()).resolve()
    path = (root / value).resolve()
    if not path.is_relative_to(root):
        raise ReleaseError("Plugin paths must remain inside the plugin checkout.")
    return path


def package_id() -> str:
    value = os.environ.get("PLUGIN_PACKAGE_ID") or os.environ["GITHUB_REPOSITORY"].split("/")[-1]
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]*", value):
        raise ReleaseError("Invalid plugin package ID.")
    return value


def project_path() -> Path:
    configured = os.environ.get("PLUGIN_PROJECT", "")
    candidates = [configured] if configured else [f"src/{package_id()}/{package_id()}.csproj", f"{package_id()}.csproj"]
    for candidate in candidates:
        path = local_path(candidate)
        if path.is_file() and path.suffix == ".csproj":
            return path
    raise ReleaseError("Plugin project was not found.")


def release_tag(environment: dict[str, str] | None = None) -> str | None:
    env = os.environ if environment is None else environment
    version = env.get("PLUGIN_VERSION", "")
    if version:
        if not VERSION.fullmatch(version):
            raise ReleaseError("The requested version must be a NuGet release version without a v prefix.")
        if env.get("GITHUB_REF_TYPE") == "tag" and env.get("GITHUB_REF_NAME") != "v" + version:
            raise ReleaseError("The requested version does not match the triggering tag.")
        return "v" + version
    if env.get("GITHUB_REF_TYPE") == "tag":
        tag = env.get("GITHUB_REF_NAME", "")
        if not tag.startswith("v") or not VERSION.fullmatch(tag[1:]):
            raise ReleaseError("Release tags must have the form vMAJOR.MINOR.PATCH.")
        return tag
    return None


def publication_allowed(environment: dict[str, str] | None = None) -> bool:
    env = os.environ if environment is None else environment
    return env.get("PLUGIN_PUBLISH") == "true" and (
        (env.get("GITHUB_EVENT_NAME") == "push" and env.get("GITHUB_REF_TYPE") == "tag")
        or (env.get("GITHUB_EVENT_NAME") == "workflow_dispatch" and bool(env.get("PLUGIN_VERSION")))
    )


def validate_tag(tag: str, version: str) -> None:
    if tag != "v" + version:
        raise ReleaseError("The release tag does not match the project package version.")
    tagged = run("git", "rev-parse", f"refs/tags/{tag}^{{commit}}", capture=True)
    if tagged != run("git", "rev-parse", "HEAD", capture=True):
        raise ReleaseError("The checked-out source must be the exact release tag commit.")
    run("git", "merge-base", "--is-ancestor", tagged, "origin/main")


def inspect_package(path: Path, expected_id: str, expected_version: str) -> None:
    if path.name != f"{expected_id}.{expected_version}.nupkg":
        raise ReleaseError("The package filename does not match its release identity.")
    if path.stat().st_size > 320 * MIB:
        raise ReleaseError("The package exceeds the marketplace download limit.")
    with zipfile.ZipFile(path) as archive:
        entries = archive.infolist()
        names = [entry.filename for entry in entries]
        if len(set(names)) != len(names):
            raise ReleaseError("The package contains duplicate ZIP entries.")
        if sum(entry.file_size for entry in entries) > 640 * MIB or any(entry.file_size > 128 * MIB for entry in entries):
            raise ReleaseError("The package exceeds marketplace extraction limits.")
        for name in names:
            normalized = name.replace("\\", "/")
            if normalized.startswith("/") or ".." in normalized.split("/") or ":" in normalized:
                raise ReleaseError("The package contains an unsafe entry path.")
        manifests = [entry for entry in entries if entry.filename.endswith(".nuspec")]
        if len(manifests) != 1 or manifests[0].file_size > MIB:
            raise ReleaseError("The package must contain one bounded NuGet manifest.")
        root = ET.fromstring(archive.read(manifests[0]))
        metadata = next((element for element in root if element.tag.split("}")[-1] == "metadata"), None)
        fields = {} if metadata is None else {element.tag.split("}")[-1]: element.text for element in metadata}
        if (fields.get("id"), fields.get("version")) != (expected_id, expected_version):
            raise ReleaseError("The NuGet manifest does not match its release identity.")
        if archive.testzip() is not None:
            raise ReleaseError("The package failed ZIP integrity verification.")


def extension(variable: str, *arguments: str) -> None:
    configured = os.environ.get(variable, "")
    if configured:
        path = local_path(configured)
        if not path.is_file() or path.suffix != ".ps1":
            raise ReleaseError("Plugin extensions must be repository-local PowerShell scripts.")
        run("pwsh", "-NoLogo", "-NoProfile", "-File", str(path), *arguments)


def test() -> None:
    project = str(project_path())
    run("dotnet", "restore", project, "--locked-mode")
    run("dotnet", "format", project, "--verify-no-changes", "--no-restore", "--verbosity", "minimal")
    # A repository can have auxiliary tests that do not reference the actual plugin.
    run("dotnet", "build", project, "--configuration", "Release", "--no-restore")
    tests_root = local_path("tests")
    suites = sorted(tests_root.rglob("*.Tests.csproj")) if tests_root.is_dir() else []
    for suite in suites:
        run("dotnet", "restore", str(suite), "--locked-mode")
        results = str(Path(os.environ.get("RUNNER_TEMP", tempfile.gettempdir())) / "plugin-test-results" / suite.stem)
        run("dotnet", "test", str(suite), "--configuration", "Release", "--no-restore", "--results-directory", results, "--logger", "trx")
    extension("PLUGIN_TEST_SCRIPT", "-Configuration", "Release")


class GitHub:
    def __init__(self, repository: str):
        self.repository = repository

    def release(self, tag: str) -> dict | None:
        request = Request(
            f"https://api.github.com/repos/{self.repository}/releases/tags/{tag}",
            headers={"Authorization": "Bearer " + os.environ["GH_TOKEN"], "Accept": "application/vnd.github+json"},
        )
        try:
            with urlopen(request, timeout=60) as response:
                return json.load(response)
        except HTTPError as error:
            if error.code == 404:
                error.close()
                return None
            raise

    def download(self, tag: str, name: str, directory: Path) -> Path:
        run("gh", "release", "download", tag, "--repo", self.repository, "--pattern", name, "--dir", str(directory))
        return directory / name

    def create(self, tag: str, package: Path) -> None:
        run("gh", "release", "create", tag, str(package), "--repo", self.repository, "--verify-tag", "--title", tag, "--generate-notes")

    def upload(self, tag: str, package: Path) -> None:
        # Deliberately omit --clobber: published release assets are immutable.
        run("gh", "release", "upload", tag, str(package), "--repo", self.repository)


def matching_asset(release: dict | None, filename: str) -> dict | None:
    if release is None:
        return None
    if release.get("draft"):
        raise ReleaseError("Draft release assets cannot be selected for publication.")
    matches = [asset for asset in release["assets"] if asset["name"] == filename]
    if len(matches) > 1:
        raise ReleaseError("The release contains duplicate package assets.")
    return matches[0] if matches else None


def select_package(api: GitHub, tag: str | None, built: Path, destination: Path, mirror: bool) -> Path:
    if tag and matching_asset(api.release(tag), built.name):
        return api.download(tag, built.name, destination)
    if mirror:
        raise ReleaseError("Mirroring requires the existing published release asset.")
    selected = destination / built.name
    shutil.copyfile(built, selected)
    return selected


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


class NuGetRegistry:
    def request(self, url: str):
        # Authenticate only to GitHub Packages, including service-index supplied URLs.
        if not url.startswith("https://nuget.pkg.github.com/SkyCD/"):
            raise ReleaseError("Unexpected NuGet package endpoint.")
        credentials = f"{os.environ['GITHUB_ACTOR']}:{os.environ['GH_TOKEN']}".encode()
        return build_opener(PackageRedirectHandler()).open(
            Request(url, headers={"Authorization": "Basic " + base64.b64encode(credentials).decode()}), timeout=60
        )

    def package_digest(self, package_id: str, version: str) -> str | None:
        with self.request("https://nuget.pkg.github.com/SkyCD/index.json") as response:
            index = json.load(response)
        addresses = [resource["@id"] for resource in index["resources"] if resource["@type"] == "PackageBaseAddress/3.0.0"]
        if len(addresses) != 1:
            raise ReleaseError("The NuGet service does not provide one package download endpoint.")
        normalized_id, normalized_version = package_id.lower(), version.lower()
        url = f"{addresses[0].rstrip('/')}/{normalized_id}/{normalized_version}/{normalized_id}.{normalized_version}.nupkg"
        try:
            with self.request(url) as response:
                checksum = hashlib.sha256()
                count = 0
                while chunk := response.read(MIB):
                    count += len(chunk)
                    if count > 320 * MIB:
                        raise ReleaseError("The existing registry package exceeds the download limit.")
                    checksum.update(chunk)
                return checksum.hexdigest()
        except HTTPError as error:
            if error.code == 404:
                error.close()
                return None
            raise


class PackageRedirectHandler(HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, new_url):
        if urlparse(new_url).scheme != "https":
            raise ReleaseError("Registry downloads must remain on HTTPS.")
        redirected = super().redirect_request(request, response, code, message, headers, new_url)
        if redirected is not None and urlparse(request.full_url).netloc != urlparse(new_url).netloc:
            redirected.remove_header("Authorization")
        return redirected


def pack() -> None:
    project = str(project_path())
    run("dotnet", "restore", project, "--locked-mode")
    version = run("dotnet", "msbuild", project, "-getProperty:PackageVersion", capture=True)
    if not VERSION.fullmatch(version):
        raise ReleaseError("The project PackageVersion is not a supported NuGet version.")
    tag = release_tag()
    if tag:
        validate_tag(tag, version)
    artifact_directory = local_path(".plugin-release-build")
    selected_directory = local_path(".plugin-release-selected")
    artifact_directory.mkdir()
    selected_directory.mkdir()
    run("dotnet", "pack", project, "--configuration", "Release", "--no-restore", "--output", str(artifact_directory))
    built = artifact_directory / f"{package_id()}.{version}.nupkg"
    inspect_package(built, package_id(), version)
    api = GitHub(os.environ["GITHUB_REPOSITORY"])
    selected = select_package(api, tag, built, selected_directory, bool(os.environ.get("PLUGIN_VERSION")))
    # Native verification checks the final bytes, including reused release assets.
    inspect_package(selected, package_id(), version)
    manifest = {
        "packageId": package_id(), "version": version, "tag": tag,
        "filename": selected.name, "sha256": digest(selected),
        "publish": publication_allowed(), "repository": os.environ["GITHUB_REPOSITORY"],
    }
    (selected_directory / "release.json").write_text(json.dumps(manifest), encoding="utf-8")


def verify() -> None:
    directory = Path(os.environ["PLUGIN_ARTIFACT_DIRECTORY"])
    manifest = json.loads((directory / "release.json").read_text(encoding="utf-8"))
    package = local_path(manifest["filename"], directory)
    inspect_package(package, package_id(), manifest["version"])
    if digest(package) != manifest["sha256"]:
        raise ReleaseError("The selected package does not match its verification manifest.")
    extension("PLUGIN_PACKAGE_CHECK_SCRIPT", "-PackagePath", str(package))


def publish(api: GitHub | None = None, directory: Path | None = None, registry: NuGetRegistry | None = None) -> None:
    if not publication_allowed():
        raise ReleaseError("Publishing is disabled for this event or was not explicitly requested.")
    directory = directory or Path.cwd()
    manifest = json.loads((directory / "release.json").read_text(encoding="utf-8"))
    repository = os.environ["GITHUB_REPOSITORY"]
    if not manifest["publish"] or manifest["repository"] != repository or manifest["tag"] != release_tag():
        raise ReleaseError("The artifact was not prepared for this publication request.")
    package = local_path(manifest["filename"], directory)
    inspect_package(package, manifest["packageId"], manifest["version"])
    if manifest["tag"] != "v" + manifest["version"] or digest(package) != manifest["sha256"]:
        raise ReleaseError("The selected package does not match its publication manifest.")
    api = api or GitHub(repository)
    existing = api.release(manifest["tag"])
    asset = matching_asset(existing, package.name)
    if asset:
        with tempfile.TemporaryDirectory() as scratch:
            previous = api.download(manifest["tag"], package.name, Path(scratch))
            if digest(previous) != digest(package):
                raise ReleaseError("The existing release asset differs; immutable assets cannot be replaced.")
    # An existing registry version must be byte-identical; --skip-duplicate would hide mismatches.
    registry = registry or NuGetRegistry()
    registry_digest = registry.package_digest(manifest["packageId"], manifest["version"])
    if registry_digest is not None and registry_digest != digest(package):
        raise ReleaseError("The existing registry package differs; immutable versions cannot be replaced.")
    if registry_digest is None:
        # Concurrent conflicting uploads fail closed instead of being silently skipped.
        run("dotnet", "nuget", "push", str(package), "--source", "https://nuget.pkg.github.com/SkyCD/index.json", "--api-key", os.environ["GH_TOKEN"])
    if existing is None:
        api.create(manifest["tag"], package)
    elif asset is None:
        api.upload(manifest["tag"], package)


if __name__ == "__main__":
    commands = {"test": test, "pack": pack, "verify": verify, "publish": publish}
    if len(sys.argv) != 2 or sys.argv[1] not in commands:
        sys.exit("Usage: plugin_release.py test|pack|verify|publish")
    commands[sys.argv[1]]()
