"""Offline release regression tests: no package registry or release writes."""

import contextlib
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile
from urllib.error import HTTPError
from urllib.request import Request

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import plugin_release as release


class FakeGitHub:
    def __init__(self, source=None, existing=None):
        self.source = source
        self.existing = existing
        self.writes = []

    def release(self, tag):
        return self.existing

    def download(self, tag, name, directory):
        target = directory / name
        shutil.copyfile(self.source, target)
        return target

    def create(self, tag, package):
        self.writes.append(("create", tag))

    def upload(self, tag, package):
        self.writes.append(("upload", tag))


class FakeRegistry:
    def __init__(self, checksum=None):
        self.checksum = checksum

    def package_digest(self, package_id, version):
        return self.checksum


def package(path, package_id="Example.Plugin", version="1.2.3", extra=None):
    with zipfile.ZipFile(path, "w") as archive:
        archive.writestr("Example.Plugin.nuspec", f"<package><metadata><id>{package_id}</id><version>{version}</version></metadata></package>")
        archive.writestr("lib/net10.0/Example.Plugin.dll", "managed-payload")
        for name, value in (extra or {}).items():
            archive.writestr(name, value)
    return path


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory()
        self.addCleanup(self.scratch.cleanup)
        self.root = Path(self.scratch.name)
        self.package = package(self.root / "Example.Plugin.1.2.3.nupkg")

    def environment(self, **overrides):
        return {
            "GITHUB_REPOSITORY": "SkyCD/Example.Plugin", "GH_TOKEN": "fake-test-token",
            "GITHUB_EVENT_NAME": "push", "GITHUB_REF_TYPE": "tag", "GITHUB_REF_NAME": "v1.2.3",
            "PLUGIN_PUBLISH": "true", **overrides,
        }

    def manifest(self):
        (self.root / "release.json").write_text(json.dumps({
            "packageId": "Example.Plugin", "version": "1.2.3", "filename": self.package.name,
            "tag": "v1.2.3", "sha256": release.digest(self.package), "publish": True,
            "repository": "SkyCD/Example.Plugin",
        }))

    def test_publication_requires_explicit_opt_in_and_release_event(self):
        for event in ["pull_request", "pull_request_target", "merge_group", "workflow_run", "release"]:
            with self.subTest(event=event):
                self.assertFalse(release.publication_allowed(self.environment(GITHUB_EVENT_NAME=event)))
        self.assertFalse(release.publication_allowed(self.environment(PLUGIN_PUBLISH="false")))
        self.assertFalse(release.publication_allowed(self.environment(GITHUB_REF_TYPE="branch")))
        self.assertFalse(release.publication_allowed(self.environment(GITHUB_EVENT_NAME="workflow_dispatch")))
        self.assertTrue(release.publication_allowed(self.environment()))
        self.assertTrue(release.publication_allowed(self.environment(GITHUB_EVENT_NAME="workflow_dispatch", PLUGIN_VERSION="1.2.3")))

    def test_dry_run_never_reaches_registry_or_release_writes(self):
        self.manifest()
        api = FakeGitHub()
        with patch.dict(os.environ, self.environment(PLUGIN_PUBLISH="false"), clear=True), patch.object(release, "run") as command:
            with self.assertRaises(release.ReleaseError):
                release.publish(api, self.root, FakeRegistry())
            command.assert_not_called()
        self.assertEqual([], api.writes)

    def test_package_identity_and_unsafe_entries_are_rejected(self):
        for extra in [{"../escape": "bad"}, {"lib\\..\\escape": "bad"}, {"C:/escape": "bad"}]:
            package(self.package, extra=extra)
            with self.assertRaises(release.ReleaseError):
                release.inspect_package(self.package, "Example.Plugin", "1.2.3")
        package(self.package, version="1.2.4")
        with self.assertRaises(release.ReleaseError):
            release.inspect_package(self.package, "Example.Plugin", "1.2.3")

    def test_existing_asset_is_reused_and_mirror_never_falls_back_to_rebuild(self):
        existing = self.root / "old.nupkg"
        package(existing, extra={"original-release": "preserve-me"})
        api = FakeGitHub(existing, {"assets": [{"name": self.package.name}]})
        destination = self.root / "selected"
        destination.mkdir()
        selected = release.select_package(api, "v1.2.3", self.package, destination, True)
        self.assertEqual(existing.read_bytes(), selected.read_bytes())
        with self.assertRaises(release.ReleaseError):
            release.select_package(FakeGitHub(), "v1.2.3", self.package, destination, True)

    def test_matching_immutable_asset_is_not_uploaded_again(self):
        self.manifest()
        api = FakeGitHub(self.package, {"assets": [{"name": self.package.name}]})
        with patch.dict(os.environ, self.environment(), clear=True), patch.object(release, "run") as command:
            release.publish(api, self.root, FakeRegistry())
            self.assertEqual("push", command.call_args.args[2])
        self.assertEqual([], api.writes)

    def test_different_immutable_asset_prevents_all_publication(self):
        self.manifest()
        previous = package(self.root / "previous.nupkg", extra={"different": "payload"})
        api = FakeGitHub(previous, {"assets": [{"name": self.package.name}]})
        with patch.dict(os.environ, self.environment(), clear=True), patch.object(release, "run") as command:
            with self.assertRaises(release.ReleaseError):
                release.publish(api, self.root, FakeRegistry())
            command.assert_not_called()
        self.assertEqual([], api.writes)

    def test_missing_release_and_missing_asset_use_distinct_non_overwriting_operations(self):
        self.manifest()
        for existing, operation in [(None, "create"), ({"assets": []}, "upload")]:
            api = FakeGitHub(existing=existing)
            with patch.dict(os.environ, self.environment(), clear=True), patch.object(release, "run"):
                release.publish(api, self.root, FakeRegistry())
            self.assertEqual([(operation, "v1.2.3")], api.writes)

    def test_verify_passes_selected_bytes_to_native_hook(self):
        self.manifest()
        environment = self.environment(PLUGIN_ARTIFACT_DIRECTORY=str(self.root))
        with patch.dict(os.environ, environment, clear=True), patch.object(release, "extension") as hook:
            release.verify()
            hook.assert_called_once_with("PLUGIN_PACKAGE_CHECK_SCRIPT", "-PackagePath", str(self.package))
        self.package.write_bytes(b"corrupt")
        with patch.dict(os.environ, environment, clear=True), patch.object(release, "extension") as hook:
            with self.assertRaises(zipfile.BadZipFile):
                release.verify()
            hook.assert_not_called()

    def test_existing_registry_version_must_match_selected_bytes(self):
        self.manifest()
        api = FakeGitHub(self.package, {"assets": [{"name": self.package.name}]})
        with patch.dict(os.environ, self.environment(), clear=True), patch.object(release, "run") as command:
            release.publish(api, self.root, FakeRegistry(release.digest(self.package)))
            command.assert_not_called()
            with self.assertRaises(release.ReleaseError):
                release.publish(api, self.root, FakeRegistry("different-digest"))
            command.assert_not_called()
        self.assertEqual([], api.writes)

    def test_registry_download_hashes_actual_bytes_and_only_404_means_absent(self):
        index = {"resources": [{"@type": "PackageBaseAddress/3.0.0", "@id": "https://nuget.pkg.github.com/SkyCD/download"}]}
        registry = release.NuGetRegistry()
        with patch.object(registry, "request", side_effect=[io.BytesIO(json.dumps(index).encode()), self.package.open("rb")]):
            self.assertEqual(release.digest(self.package), registry.package_digest("Example.Plugin", "1.2.3"))
        for status in [404, 401, 403, 500]:
            error = HTTPError("https://example.invalid", status, "failure", {}, io.BytesIO())
            self.addCleanup(error.close)
            with patch.object(registry, "request", side_effect=[io.BytesIO(json.dumps(index).encode()), error]):
                if status == 404:
                    self.assertIsNone(registry.package_digest("Example.Plugin", "1.2.3"))
                else:
                    with self.assertRaises(HTTPError):
                        registry.package_digest("Example.Plugin", "1.2.3")

    def test_registry_redirect_does_not_forward_credentials_to_storage(self):
        original = Request("https://nuget.pkg.github.com/SkyCD/download/package", headers={"Authorization": "secret"})
        handler = release.PackageRedirectHandler()
        redirected = handler.redirect_request(original, None, 302, "Found", {}, "https://storage.example.invalid/package")
        self.assertIsNone(redirected.get_header("Authorization"))
        with self.assertRaises(release.ReleaseError):
            handler.redirect_request(original, None, 302, "Found", {}, "http://storage.example.invalid/package")

    def test_plugin_is_built_even_when_auxiliary_tests_exist(self):
        project = self.root / "Example.Plugin.csproj"
        project.touch()
        tests = self.root / "tests"
        tests.mkdir()
        (tests / "Auxiliary.Tests.csproj").touch()
        with contextlib.chdir(self.root), patch.dict(os.environ, self.environment(), clear=True), patch.object(release, "run") as command, patch.object(release, "extension"):
            release.test()
        self.assertTrue(any(call.args[:3] == ("dotnet", "build", str(project)) for call in command.call_args_list))

    def test_failed_command_does_not_expose_secret_arguments(self):
        with patch.object(subprocess, "run", side_effect=subprocess.CalledProcessError(1, ["dotnet", "fake-secret"])):
            with self.assertRaises(release.ReleaseError) as error:
                release.run("dotnet", "fake-secret")
        self.assertNotIn("fake-secret", str(error.exception))

    def test_tag_and_manual_version_must_agree(self):
        with self.assertRaises(release.ReleaseError):
            release.release_tag(self.environment(PLUGIN_VERSION="1.2.4"))
        with self.assertRaises(release.ReleaseError):
            release.release_tag(self.environment(PLUGIN_VERSION="v1.2.3"))

    def test_actual_git_tag_must_match_project_and_be_on_main(self):
        repository = self.root / "repo"
        repository.mkdir()
        def git(*args):
            return subprocess.check_output(["git", "-C", str(repository), *args], text=True).strip()
        git("init", "-q")
        git("config", "user.name", "Release tests")
        git("config", "user.email", "release-tests@example.invalid")
        git("commit", "--allow-empty", "-qm", "Initial")
        git("update-ref", "refs/remotes/origin/main", "HEAD")
        git("tag", "v1.2.3")
        with contextlib.chdir(repository):
            release.validate_tag("v1.2.3", "1.2.3")
            with self.assertRaises(release.ReleaseError):
                release.validate_tag("v1.2.3", "1.2.4")
        git("commit", "--allow-empty", "-qm", "Unmerged")
        git("tag", "v1.2.4")
        with contextlib.chdir(repository):
            with self.assertRaises(release.ReleaseError):
                release.validate_tag("v1.2.4", "1.2.4")
            with self.assertRaises(release.ReleaseError):
                release.validate_tag("v1.2.3", "1.2.3")


if __name__ == "__main__":
    unittest.main()
