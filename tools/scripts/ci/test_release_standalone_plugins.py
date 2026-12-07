from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import release_standalone_plugins as batch


class ReleasePlanningTests(unittest.TestCase):
    def test_minor_bump_uses_highest_version_and_resets_patch(self):
        self.assertEqual("1.4.0", batch.next_minor(["0.9.9", "1.2.5", "1.3.8"]))
        self.assertEqual("0.2.0", batch.next_minor(["0.1.0"]))

    def test_unsupported_versions_fail_closed(self):
        for value in ["1.2", "1.2.3-preview", "$(Version)", "01.2.3", "v1.2.3"]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                batch.version(value)

    def test_ci_and_test_only_changes_do_not_release(self):
        self.assertFalse(batch.package_changed([]))
        self.assertFalse(batch.package_changed([".github/workflows/test.yml", "tests/Test.cs"]))
        self.assertTrue(batch.package_changed(["README.md"]))
        self.assertTrue(batch.package_changed(["src/Plugin.cs"]))
        self.assertTrue(batch.package_changed(["Directory.Build.props"]))

    def test_only_published_primary_package_assets_count(self):
        releases = [
            {"tag_name": "v1.0.0", "draft": False, "prerelease": False,
             "assets": [{"name": "Plugin.1.0.0.nupkg"}]},
            {"tag_name": "v2.0.0", "draft": False, "prerelease": False, "assets": []},
            {"tag_name": "v3.0.0", "draft": True, "prerelease": False,
             "assets": [{"name": "Plugin.3.0.0.nupkg"}]},
        ]
        self.assertEqual(["1.0.0"], list(batch.published_versions(releases, "Plugin")))

    def test_bump_preserves_layout_and_dependency_versions(self):
        text = '<Project>\r\n<Version>0.1.2</Version><PackageVersion>0.1.2</PackageVersion>\r\n<PackageReference Version="4.0.0" /></Project>'
        updated = batch.bump_files({"Plugin.csproj": text}, "0.2.0")["Plugin.csproj"]
        self.assertEqual(text.replace(">0.1.2<", ">0.2.0<"), updated)

    def test_companion_projects_are_bumped_together(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            for name in ["Plugin", "Plugin.Contracts"]:
                project = root / "src" / name / f"{name}.csproj"
                project.parent.mkdir(parents=True)
                project.write_text("<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup></Project>")
            files = batch.version_files(root, "Plugin")
            self.assertEqual(2, len(files))
            self.assertTrue(all("<Version>1.1.0</Version>" in text for text in batch.bump_files(files, "1.1.0").values()))

    def test_pagination_reads_every_page(self):
        with patch.object(batch, "api", side_effect=[list(range(100)), [100]]) as api:
            self.assertEqual(list(range(101)), batch.pages("orgs/SkyCD/repos?type=public"))
            self.assertIn("&per_page=100&page=2", api.call_args.args[0])

    def test_repository_input_cannot_escape_owner(self):
        for repo in ["Other/SkyCD.Plugin.Test", "SkyCD/SkyCD", "SkyCD/SkyCD.Plugin.Test/../Other"]:
            with self.subTest(repo=repo), self.assertRaises(ValueError):
                batch.release(repo, True, 1)


class MergeSafetyTests(unittest.TestCase):
    def pull(self, state="clean"):
        return {"head": {"sha": "expected"}, "merged": False, "state": "open", "mergeable_state": state}

    def test_changed_pr_head_is_rejected(self):
        with patch.object(batch, "api", return_value=self.pull()), self.assertRaisesRegex(RuntimeError, "changed"):
            batch.wait_for_merge("SkyCD/Plugin", 1, "other", 1)

    def test_successful_checks_merge_exact_sha(self):
        check = {"status": "completed", "conclusion": "success"}
        with patch.object(batch, "pages", return_value=[check]), patch.object(batch, "api", side_effect=[
            self.pull(), {"state": "pending", "total_count": 0}, {"merged": True, "sha": "merged"}
        ]) as api:
            self.assertEqual("merged", batch.wait_for_merge("SkyCD/Plugin", 1, "expected", 1))
            self.assertEqual({"sha": "expected", "merge_method": "squash"}, api.call_args.args[1])

    def test_failed_checks_never_merge(self):
        with patch.object(batch, "pages", return_value=[{"status": "completed", "conclusion": "failure"}]), patch.object(batch, "api", side_effect=[
            self.pull(), {"state": "pending", "total_count": 0}
        ]) as api, self.assertRaisesRegex(RuntimeError, "failing checks"):
            batch.wait_for_merge("SkyCD/Plugin", 1, "expected", 1)
        self.assertTrue(all(len(call.args) == 1 for call in api.call_args_list))

    def test_blocked_or_missing_checks_never_merge(self):
        for state, checks in [("blocked", [{"status": "completed", "conclusion": "success"}]), ("clean", [])]:
            with self.subTest(state=state), patch.object(batch, "pages", return_value=checks), patch.object(batch, "api", side_effect=[
                self.pull(state), {"state": "pending", "total_count": 0}
            ]) as api, patch.object(batch.time, "monotonic", side_effect=[0, 0, 2]), patch.object(batch.time, "sleep"), self.assertRaises(TimeoutError):
                batch.wait_for_merge("SkyCD/Plugin", 1, "expected", 1)
            self.assertTrue(all(len(call.args) == 1 for call in api.call_args_list))


class DryRunIntegrationTests(unittest.TestCase):
    def test_real_git_comparison_dry_run_has_no_api_writes(self):
        with tempfile.TemporaryDirectory() as temporary:
            source = Path(temporary)
            batch.run("git", "init", "--initial-branch=main", str(source))
            project = source / "src" / "SkyCD.Plugin.Test" / "SkyCD.Plugin.Test.csproj"
            project.parent.mkdir(parents=True)
            project.write_text("<Project><PropertyGroup><Version>0.1.0</Version></PropertyGroup></Project>")
            batch.run("git", "add", ".", cwd=source)
            batch.run("git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-m", "initial", cwd=source)
            batch.run("git", "tag", "v0.1.0", cwd=source)
            (source / "src" / "Plugin.cs").write_text("class Plugin {}")
            batch.run("git", "add", ".", cwd=source)
            batch.run("git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-m", "feature", cwd=source)
            metadata = {"name": "SkyCD.Plugin.Test", "archived": False, "fork": False, "disabled": False,
                        "default_branch": "main", "clone_url": str(source)}
            releases = [{"tag_name": "v0.1.0", "draft": False, "prerelease": False,
                         "assets": [{"name": "SkyCD.Plugin.Test.0.1.0.nupkg"}]}]
            with patch.object(batch, "api", side_effect=[metadata, releases, []]) as api:
                self.assertEqual("Would release SkyCD/SkyCD.Plugin.Test v0.2.0", batch.release("SkyCD/SkyCD.Plugin.Test", True, 1))
                self.assertTrue(all(len(call.args) == 1 for call in api.call_args_list))
            self.assertEqual("v0.1.0", batch.run("git", "tag", cwd=source))


class RetryIntegrationTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        batch.run("git", "init", "--initial-branch=main", str(self.root))
        self.project = self.root / "SkyCD.Plugin.Test.csproj"
        self.project.write_bytes(b"<Project>\r\n<Version>0.1.0</Version>\r\n</Project>\r\n")
        self.commit()
        batch.run("git", "tag", "v0.1.0", cwd=self.root)
        self.project.write_bytes(self.project.read_bytes().replace(b"0.1.0", b"0.2.0"))
        self.bump = self.commit()
        (self.root / "Feature.cs").write_text("class Feature {}")
        self.head = self.commit()

    def commit(self):
        batch.run("git", "add", ".", cwd=self.root)
        batch.run("git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-m", "test", cwd=self.root)
        return batch.run("git", "rev-parse", "HEAD", cwd=self.root)

    def test_original_parent_validation_handles_crlf_and_advanced_main(self):
        batch.validate_bump_branch(self.root, "SkyCD.Plugin.Test", self.head, self.bump, "0.2.0")
        self.assertEqual(self.head, batch.run("git", "rev-parse", "HEAD", cwd=self.root))

    def test_source_change_is_not_a_version_only_bump(self):
        with self.assertRaisesRegex(RuntimeError, "version-only"):
            batch.validate_bump_branch(self.root, "SkyCD.Plugin.Test", self.head, self.head, "0.2.0")

    def test_merged_untagged_bump_is_resumed_after_main_advances(self):
        metadata = {"name": "SkyCD.Plugin.Test", "archived": False, "fork": False, "disabled": False,
                    "default_branch": "main", "clone_url": str(self.root)}
        releases = [{"tag_name": "v0.1.0", "draft": False, "prerelease": False,
                     "assets": [{"name": "SkyCD.Plugin.Test.0.1.0.nupkg"}]}]
        prior = [{"head": {"ref": "automation/release-v0.2.0"}, "merged_at": "date", "number": 1}]
        with patch.object(batch, "api", side_effect=[metadata, releases, prior, {"merge_commit_sha": self.bump}]) as api:
            self.assertEqual("Would release SkyCD/SkyCD.Plugin.Test v0.2.0", batch.release("SkyCD/SkyCD.Plugin.Test", True, 1))
            self.assertTrue(all(len(call.args) == 1 for call in api.call_args_list))
        with patch.object(batch, "api", side_effect=[metadata, releases, prior, {"merge_commit_sha": self.bump}, {}]) as api, patch.object(batch, "wait_for_release", return_value="published"):
            self.assertEqual("published", batch.release("SkyCD/SkyCD.Plugin.Test", False, 1))
            self.assertEqual({"ref": "refs/tags/v0.2.0", "sha": self.bump}, api.call_args.args[1])

    def test_unpublished_tag_is_not_bumped_again(self):
        batch.run("git", "tag", "v0.2.0", self.bump, cwd=self.root)
        metadata = {"name": "SkyCD.Plugin.Test", "archived": False, "fork": False, "disabled": False,
                    "default_branch": "main", "clone_url": str(self.root)}
        with patch.object(batch, "api", side_effect=[metadata, []]):
            self.assertEqual("Would wait for existing SkyCD/SkyCD.Plugin.Test v0.2.0", batch.release("SkyCD/SkyCD.Plugin.Test", True, 1))


if __name__ == "__main__":
    unittest.main()
