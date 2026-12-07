import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
from urllib.parse import quote
import xml.etree.ElementTree as ET


VERSION = re.compile(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)")
PROPERTY = re.compile(r"<(Version|PackageVersion)>([^<]+)</\1>")
OWNER = "SkyCD"


def run(*args, cwd=None):
    return subprocess.run(args, cwd=cwd, check=True, text=True, capture_output=True).stdout.strip()


def api(endpoint, data=None, method=None):
    args = ["gh", "api", endpoint]
    if data is not None:
        args += ["--method", method or "POST", "--input", "-"]
    result = subprocess.run(args, input=json.dumps(data) if data is not None else None,
                            text=True, capture_output=True)
    if result.returncode:
        raise RuntimeError(f"GitHub request failed: {endpoint}: {result.stderr.strip()}")
    return json.loads(result.stdout) if result.stdout.strip() else None


def pages(endpoint, key=None):
    separator = "&" if "?" in endpoint else "?"
    result = []
    page = 1
    while True:
        response = api(f"{endpoint}{separator}per_page=100&page={page}")
        values = response[key] if key else response
        result.extend(values)
        if len(values) < 100:
            return result
        page += 1


def version(value):
    if not VERSION.fullmatch(value):
        raise ValueError(f"Expected a stable major.minor.patch version, got {value!r}")
    return tuple(map(int, value.split(".")))


def next_minor(values):
    major, minor, _ = max(version(value) for value in values)
    return f"{major}.{minor + 1}.0"


def package_changed(paths):
    return any(not path.startswith((".github/", "tests/")) for path in paths)


def published_versions(releases, package):
    result = {}
    for release in releases:
        tag = release["tag_name"]
        if release["draft"] or release["prerelease"] or not tag.startswith("v"):
            continue
        if VERSION.fullmatch(tag[1:]) and any(
            asset["name"] == f"{package}.{tag[1:]}.nupkg" for asset in release["assets"]
        ):
            result[tag[1:]] = release
    return result


def version_files(root, package):
    candidates = list(root.glob("src/**/*.csproj")) + list(root.glob("*.csproj"))
    candidates += list(root.glob("**/Directory.Build.props"))
    result = {}
    for path in sorted(set(candidates)):
        if "tests" in path.relative_to(root).parts:
            continue
        text = path.read_bytes().decode("utf-8-sig")
        document = ET.fromstring(text)
        if document.findtext(".//IsPackable") == "false":
            continue
        matches = PROPERTY.findall(text)
        if matches:
            for _, value in matches:
                version(value)
            result[path.relative_to(root).as_posix()] = text
    if not result or not any(path.name == f"{package}.csproj" for path in candidates):
        raise RuntimeError("No supported plugin project/version properties found")
    return result


def bump_files(files, target):
    return {path: PROPERTY.sub(lambda match: f"<{match[1]}>{target}</{match[1]}>", text)
            for path, text in files.items()}


def validate_bump_branch(root, package, head, commit, target):
    parent = run("git", "rev-parse", f"{commit}^", cwd=root)
    run("git", "merge-base", "--is-ancestor", parent, head, cwd=root)
    run("git", "checkout", "--quiet", "--detach", parent, cwd=root)
    try:
        expected = bump_files(version_files(root, package), target)
    finally:
        run("git", "checkout", "--quiet", "--detach", head, cwd=root)
    changed = run("git", "diff", "--name-only", parent, commit, cwd=root).splitlines()
    if set(changed) != set(expected) or any(
        run("git", "show", f"{commit}:{path}", cwd=root) != text.replace("\r\n", "\n").strip()
        for path, text in expected.items()
    ):
        raise RuntimeError("Existing release branch differs from the expected version-only bump")


def wait_for_merge(repo, pull, expected_sha, timeout):
    endpoint = f"repos/{repo}"
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        current = api(f"{endpoint}/pulls/{pull}")
        if current["head"]["sha"] != expected_sha:
            raise RuntimeError("Release PR changed after preparation; refusing to release it")
        if current["merged"]:
            return current["merge_commit_sha"]
        if current["state"] != "open":
            raise RuntimeError("Release PR was closed without merging")
        checks = pages(f"{endpoint}/commits/{expected_sha}/check-runs", "check_runs")
        suites = pages(f"{endpoint}/commits/{expected_sha}/check-suites", "check_suites")
        status = api(f"{endpoint}/commits/{expected_sha}/status")
        good = {"success", "neutral", "skipped"}
        if any(check["status"] == "completed" and check["conclusion"] not in good for check in checks):
            raise RuntimeError(f"Release PR #{pull} has failing checks; fix/rerun them before retrying")
        if status["state"] in {"failure", "error"}:
            raise RuntimeError(f"Release PR #{pull} has failing commit statuses")
        ready = checks and any(check["conclusion"] == "success" for check in checks)
        ready = ready and all(check["status"] == "completed" and check["conclusion"] in good for check in checks)
        ready = ready and suites and all(suite["status"] == "completed" and suite["conclusion"] in good for suite in suites)
        ready = ready and (not status["total_count"] or status["state"] == "success")
        # A blocked PR must not be merged even when the token belongs to an administrator.
        if ready and current["mergeable_state"] == "clean":
            merged = api(f"{endpoint}/pulls/{pull}/merge", {"sha": expected_sha, "merge_method": "squash"}, "PUT")
            if not merged["merged"]:
                raise RuntimeError(f"GitHub declined to merge release PR #{pull}")
            return merged["sha"]
        print(f"Waiting for checks/review on {repo}#{pull}", flush=True)
        time.sleep(30)
    raise TimeoutError(f"Release PR #{pull} needs checks/review; rerun after resolving it")


def wait_for_release(repo, package, target, timeout):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        releases = pages(f"repos/{repo}/releases")
        if target in published_versions(releases, package):
            return f"Published {repo} v{target}"
        print(f"Waiting for {repo} v{target} release asset", flush=True)
        time.sleep(30)
    raise TimeoutError(f"v{target} has not published; inspect/rerun its tag workflow, then retry (do not bump again)")


def release(repo, dry_run, timeout):
    if not re.fullmatch(r"SkyCD/SkyCD\.Plugin\.[A-Za-z0-9_.-]+", repo):
        raise ValueError("Only standalone SkyCD plugin repositories are supported")
    endpoint = f"repos/{repo}"
    metadata = api(endpoint)
    if metadata["archived"] or metadata["fork"] or metadata["disabled"]:
        return f"Skipped {repo}: archived, forked or disabled"
    package = metadata["name"]
    branch = metadata["default_branch"]
    published = published_versions(pages(f"{endpoint}/releases"), package)
    with tempfile.TemporaryDirectory() as temporary:
        root = Path(temporary) / "plugin"
        run("git", "clone", "--quiet", "--no-checkout", metadata["clone_url"], str(root))
        head = run("git", "rev-parse", f"origin/{branch}", cwd=root)
        run("git", "checkout", "--quiet", "--detach", head, cwd=root)
        if not any(root.rglob("*.csproj")):
            return f"Skipped {repo}: no plugin project yet"
        files = version_files(root, package)
        declared = [value for text in files.values() for _, value in PROPERTY.findall(text)]
        tags = run("git", "tag", "--list", "v*", cwd=root).splitlines()
        stable_tags = [tag[1:] for tag in tags if VERSION.fullmatch(tag[1:])]
        primary = root / f"src/{package}/{package}.csproj"
        if not primary.exists():
            primary = root / f"{package}.csproj"
        primary_values = PROPERTY.findall(primary.read_text(encoding="utf-8-sig"))
        current = next((value for key, value in primary_values if key == "PackageVersion"), None)
        current = current or next((value for key, value in primary_values if key == "Version"), None)
        if current is None:
            unique = set(declared)
            if len(unique) != 1:
                raise RuntimeError("Ambiguous inherited version")
            current = unique.pop()
        if current in stable_tags and current not in published:
            run("git", "merge-base", "--is-ancestor", f"v{current}", head, cwd=root)
            return (f"Would wait for existing {repo} v{current}" if dry_run else
                    wait_for_release(repo, package, current, timeout))
        if published:
            latest = max(published, key=version)
            run("git", "merge-base", "--is-ancestor", f"v{latest}", head, cwd=root)
            paths = run("git", "diff", "--name-only", f"v{latest}", head, cwd=root).splitlines()
            if not package_changed(paths):
                return f"Skipped {repo}: no package changes since v{latest}"
        target = next_minor(declared + stable_tags + list(published))
        resume_sha = None
        # An untagged merged bump is resumed rather than incremented a second time.
        prior = pages(f"{endpoint}/pulls?state=closed&base={quote(branch, safe='')}&sort=updated&direction=desc")
        for pull in prior:
            if pull["head"]["ref"] == f"automation/release-v{current}" and pull.get("merged_at"):
                detail = api(f"{endpoint}/pulls/{pull['number']}")
                if current not in stable_tags and current not in published:
                    run("git", "merge-base", "--is-ancestor", detail["merge_commit_sha"], head, cwd=root)
                    validate_bump_branch(root, package, head, detail["merge_commit_sha"], current)
                    target = current
                    resume_sha = detail["merge_commit_sha"]
                    break
        release_branch = f"automation/release-v{target}"
        print(f"{repo}: {current} -> {target}", flush=True)
        if dry_run:
            return f"Would release {repo} v{target}"
        if resume_sha:
            merged_sha = resume_sha
        else:
            updated = bump_files(files, target)
            refs = api(f"{endpoint}/git/matching-refs/heads/{release_branch}")
            exact = [ref for ref in refs if ref["ref"] == f"refs/heads/{release_branch}"]
            if exact:
                commit = exact[0]["object"]["sha"]
                run("git", "fetch", "--quiet", "origin", release_branch, cwd=root)
                validate_bump_branch(root, package, head, commit, target)
            else:
                tree = api(f"{endpoint}/git/trees", {"base_tree": run("git", "rev-parse", "HEAD^{tree}", cwd=root),
                    "tree": [{"path": path, "mode": "100644", "type": "blob", "content": text}
                             for path, text in updated.items()]})
                commit = api(f"{endpoint}/git/commits", {"message": f"[2650] Bump plugin minor version to {target}",
                    "tree": tree["sha"], "parents": [head]})["sha"]
                api(f"{endpoint}/git/refs", {"ref": f"refs/heads/{release_branch}", "sha": commit})
            pulls = pages(f"{endpoint}/pulls?state=open&head={OWNER}:{release_branch}&base={quote(branch, safe='')}")
            pull = pulls[0] if pulls else api(f"{endpoint}/pulls", {
                "title": f"Bump plugin minor version to {target}", "head": release_branch, "base": branch,
                "body": f"Prepare v{target} for the manually requested standalone plugin release batch.\n\nTracking: SkyCD/SkyCD#2650. Existing checks and review requirements must pass before tagging."})
            print(pull["html_url"], flush=True)
            merged_sha = wait_for_merge(repo, pull["number"], commit, timeout)
        api(f"{endpoint}/git/refs", {"ref": f"refs/tags/v{target}", "sha": merged_sha})
        return wait_for_release(repo, package, target, timeout)


def discover():
    repositories = pages(f"orgs/{OWNER}/repos?type=public")
    return sorted(repo["full_name"] for repo in repositories
                  if repo["name"].startswith("SkyCD.Plugin.")
                  and not (repo["archived"] or repo["fork"] or repo["disabled"]))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=["discover", "release"])
    parser.add_argument("--repository")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--timeout", type=int, default=2400)
    args = parser.parse_args()
    if args.command == "discover":
        result = json.dumps(discover())
        print(result)
        if os.environ.get("GITHUB_OUTPUT"):
            with open(os.environ["GITHUB_OUTPUT"], "a") as output:
                output.write(f"repositories={result}\n")
        return
    try:
        message = release(args.repository or "", args.dry_run, args.timeout)
    except Exception as error:
        message = f"Failed {args.repository}: {error}"
        raise
    finally:
        if os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as summary:
                summary.write(message + "\n")
    print(message)


if __name__ == "__main__":
    main()
