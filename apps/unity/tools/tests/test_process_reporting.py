"""Expected failures are results; none of these tests crashes a subprocess."""
import contextlib
import io
import json
import re
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest.mock import patch

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
import build
import cli


class ProcessReportingTests(unittest.TestCase):
    def test_money_lock_update_requires_both_resolved_modules(self):
        export = self.output / 'export'
        (export / 'launcher').mkdir(parents=True)
        (export / 'launcher/gradle.lockfile').write_text('new launcher')
        locks = self.output / 'locks'
        (locks / 'launcher').mkdir(parents=True)
        (locks / 'launcher/gradle.lockfile').write_text('reviewed launcher')
        with patch.object(build, 'PROJECT', self.output), patch.object(build, 'LOCK', {'gradle': '9.1.0'}), \
             patch.object(build.subprocess, 'run') as run:
            with self.assertRaisesRegex(RuntimeError, 'unityLibrary'):
                build.regenerate_locks(export, Path('android'), {'locks': 'locks'}, {})
            self.assertEqual('reviewed launcher', (locks / 'launcher/gradle.lockfile').read_text())
            (export / 'unityLibrary').mkdir()
            (export / 'unityLibrary/gradle.lockfile').write_text('new library')
            build.regenerate_locks(export, Path('android'), {'locks': 'locks'}, {})
            self.assertEqual('new launcher', (locks / 'launcher/gradle.lockfile').read_text())
            self.assertEqual('new library', (locks / 'unityLibrary/gradle.lockfile').read_text())
            self.assertIn('--write-locks', run.call_args.args[0])
            self.assertIn('--offline', run.call_args.args[0])

    def test_both_test_platforms_share_one_preparation_and_lease(self):
        seen = []
        def result(command, log, env, completed):
            platform = command[command.index('-testPlatform') + 1]
            seen.append(platform)
            path = Path(command[command.index('-testResults') + 1])
            path.write_text('<test-run result="Passed" total="1" passed="1">'
                            '<test-case fullname="ZKube.Example.Test" /></test-run>')
            self.assertTrue(completed())
        with patch.object(build, 'OUTPUT', self.output), \
             patch.object(build, 'LOCK_PATH', self.output / 'editor.lock'), \
             patch.object(build, 'toolchain', return_value=(Path('editor'), Path('android'))), \
             patch.object(build, 'native') as native, patch.object(build, 'sync_assets') as assets, \
             patch.object(build, 'prepare') as prepare, patch.object(build, 'editor_run', side_effect=result), \
             patch.object(build, 'editor_lease', wraps=build.editor_lease) as lease, \
             patch.object(sys, 'argv', ['build.py', 'test']), contextlib.redirect_stdout(io.StringIO()):
            build.main()
            self.assertEqual(['EditMode', 'PlayMode'], seen)
            native.assert_called_once()
            self.assertIn('currencyMark', native.call_args.args[1])
            assets.assert_called_once()
            prepare.assert_called_once()
            lease.assert_called_once()

    def test_editor_actions_keep_the_committed_identity_but_exec_keeps_edits(self):
        project = self.output / 'project'
        settings = project / 'ProjectSettings/ProjectSettings.asset'
        meta = project / 'Assets/Plugins/Android/x86_64/libzkube_core_ffi.so.meta'
        for path in (settings, meta):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text('committed store identity')
        (project / 'toolchain.json').write_text((TOOLS.parent / 'toolchain.json').read_text())
        def configure(*args, **kwargs):
            settings.write_text('money identity')
            meta.write_text('money identity')
        def tests(command, log, env, completed):
            configure()
            path = Path(command[command.index('-testResults') + 1])
            path.write_text('<test-run result="Passed" total="1" passed="1">'
                            '<test-case fullname="ZKube.Example.Test" /></test-run>')
        common = (patch.object(build, 'PROJECT', project), patch.object(build, 'OUTPUT', self.output),
                  patch.object(build, 'LOCK_PATH', self.output / 'editor.lock'),
                  patch.object(build, 'toolchain', return_value=(Path('editor'), Path('android'))),
                  patch.object(build, 'native'), patch.object(build, 'sync_assets'), patch.object(build, 'prepare'))
        with contextlib.ExitStack() as stack:
            for item in common: stack.enter_context(item)
            stack.enter_context(patch.object(build, 'editor_run', side_effect=tests))
            stack.enter_context(patch.object(sys, 'argv', ['build.py', 'test']))
            stack.enter_context(contextlib.redirect_stdout(io.StringIO()))
            build.main()
        self.assertEqual('committed store identity', settings.read_text())
        self.assertEqual('committed store identity', meta.read_text())
        with contextlib.ExitStack() as stack:
            for item in common: stack.enter_context(item)
            stack.enter_context(patch.object(build, 'execute', side_effect=configure))
            stack.enter_context(patch.object(sys, 'argv', ['build.py', 'exec', '--method', 'ZKube.Editor.Example.Run']))
            build.main()
        self.assertEqual('money identity', settings.read_text())

    def test_production_without_version_fails_before_toolchain_work(self):
        with patch.object(sys, 'argv', ['build.py', 'android', '--production']), \
                patch.dict(os.environ, {}, clear=True), patch.object(build, 'toolchain') as toolchain:
            with self.assertRaisesRegex(RuntimeError, 'explicit positive ZKUBE_ANDROID_VERSION_CODE'):
                build.main()
            toolchain.assert_not_called()

    def test_production_without_signing_fails_before_toolchain_work_naming_only_the_variable(self):
        fake = {name: f'fake-{index}-value' for index, name in enumerate(build.SIGNING)}
        for missing in build.SIGNING:
            supplied = {name: value for name, value in fake.items() if name != missing}
            with patch.object(sys, 'argv', ['build.py', 'android', '--production']), \
                    patch.dict(os.environ, dict(supplied, ZKUBE_ANDROID_VERSION_CODE='3'), clear=True), \
                    patch.object(build, 'toolchain') as toolchain:
                with self.assertRaises(RuntimeError) as error:
                    build.main()
                toolchain.assert_not_called()
            self.assertEqual(f'Production signing requires {missing}', str(error.exception))
            self.assertFalse(any(value in str(error.exception) for value in fake.values()))

    def test_signing_variables_have_one_list_in_the_build_and_the_editor(self):
        source = (TOOLS.parent / 'Assets/ZKube/Editor/ZKubeBuild.cs').read_text()
        declared = re.search(r'SigningVariables =\s*\{([^}]*)\}', source)
        self.assertEqual(list(build.SIGNING), re.findall(r'"([A-Z_]+)"', declared[1]))

    def test_toolchain_checks_android_targets_and_bundletool_first(self):
        lock = json.loads((TOOLS.parent / 'toolchain.json').read_text())
        with patch.object(build.subprocess, 'check_output', return_value=''):
            with self.assertRaisesRegex(RuntimeError, 'Missing Rust Android targets'):
                build.toolchain()
        installed = '\n'.join(abi['rustTarget'] for abi in lock['androidAbis'])
        with patch.object(build.subprocess, 'check_output', return_value=installed), \
                patch.object(Path, 'is_file', return_value=False):
            with self.assertRaisesRegex(RuntimeError, 'Missing pinned bundletool'):
                build.toolchain()

    def test_partial_filter_match_does_not_claim_all_requested_suites_ran(self):
        report = ET.fromstring('<test-run result="Passed" total="2" passed="2">'
            '<test-case fullname="ZKube.Tests.MoneyOverview.MoneyOverviewTests.Connect" />'
            '<test-case fullname="ZKube.Tests.StoreAppPageJourneyTests.Name" /></test-run>')
        self.assertEqual(build.missing_test_filters(report,
            'ZKube.Tests.MoneyOverviewTests;ZKube.Tests.StoreAppPageJourneyTests'),
            ['ZKube.Tests.MoneyOverviewTests'])
        self.assertEqual(build.missing_test_filters(report,
            'ZKube.Tests.MoneyOverview.MoneyOverviewTests;ZKube.Tests.StoreAppPageJourneyTests'), [])
        self.assertEqual(build.missing_test_filters(report, 'ZKube'), [])

    def test_pattern_selection_is_verified_against_case_names(self):
        report = ET.fromstring('<test-run><test-case fullname="ZKube.Tests.Board.Move(2)" /></test-run>')
        self.assertEqual(build.missing_test_filters(report, r'Board\.Move\(\d\)'), [])
        self.assertEqual(build.missing_test_filters(report, 'ZKubeXTests'), ['ZKubeXTests'])
        with self.assertRaisesRegex(RuntimeError, 'Empty Unity test filter'):
            build.missing_test_filters(report, 'ZKube;')
        with self.assertRaisesRegex(RuntimeError, 'Cannot verify Unity test filter'):
            build.missing_test_filters(report, '[')

    def setUp(self):
        scratch = TOOLS.parents[2] / "build/unity/tooling-tests"
        scratch.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(dir=scratch)
        self.addCleanup(self.temporary.cleanup)
        self.output = Path(self.temporary.name)

    def test_expected_errors_exit_one_with_one_line_and_result_path(self):
        for error in (RuntimeError("lease held\nstack detail"), TimeoutError("command pending"),
                      subprocess.TimeoutExpired("editor", 45), FileNotFoundError("report missing"),
                      subprocess.CalledProcessError(1, ["compiler", "private argument"]),
                      SystemExit("test report missing")):
            with self.subTest(error=type(error).__name__):
                def fail():
                    raise error
                output = io.StringIO()
                with contextlib.redirect_stdout(output), self.assertRaises(SystemExit) as exit_result:
                    cli.run_main(fail, self.output / "results.txt")
                self.assertEqual(exit_result.exception.code, 1)
                self.assertEqual(len(output.getvalue().splitlines()), 1)
                self.assertIn(str(self.output / "results.txt"), output.getvalue())
                self.assertNotIn("private argument", output.getvalue())

    def test_script_bug_keeps_traceback(self):
        def bug():
            raise KeyError("unexpected implementation defect")
        with self.assertRaises(KeyError):
            cli.run_main(bug)

    def test_lease_covers_work_before_editor_and_can_be_inherited(self):
        path = self.output / "editor.lock"
        with patch.object(build, "LOCK_PATH", path), build.editor_lease() as fd:
            code = ("import sys; sys.path.insert(0, sys.argv[1]); "
                    "import build; from pathlib import Path; from cli import run_main; "
                    "build.LOCK_PATH=Path(sys.argv[2])\n"
                    "def main():\n"
                    "    with build.editor_lease(): pass\n"
                    "run_main(main)")
            command = [sys.executable, "-c", code, str(TOOLS), str(path)]
            rejected = subprocess.run(command, text=True, capture_output=True)
            self.assertEqual(rejected.returncode, 1)
            self.assertIn("Another Unity build/test operation is active", rejected.stdout)
            self.assertEqual(rejected.stderr, "")
            inherited = subprocess.run(command, pass_fds=(fd,), text=True, capture_output=True,
                                       env=dict(os.environ, ZKUBE_EDITOR_LEASE_FD=str(fd)))
            self.assertEqual(inherited.returncode, 0)
            self.assertNotIn("active", inherited.stdout)
            self.assertEqual(inherited.stderr, "")

    def test_build_rejects_held_lease_before_toolchain_or_dependency_work(self):
        path = self.output / "editor.lock"
        with patch.object(build, "LOCK_PATH", path), build.editor_lease(), \
             patch.object(build, "toolchain") as toolchain, patch.object(build, "run") as run, \
             patch.object(sys, "argv", ["build.py", "android"]):
            with self.assertRaisesRegex(RuntimeError, "Another Unity"):
                build.main()
            toolchain.assert_not_called()
            run.assert_not_called()

    def test_build_does_not_print_success_for_a_partially_matched_filter(self):
        def editor_result(*args):
            (self.output / 'editmode-tests.xml').write_text(
                '<test-run result="Passed" total="1" passed="1">'
                '<test-case fullname="ZKube.Present.Case" /></test-run>')
        output = io.StringIO()
        with patch.object(build, 'OUTPUT', self.output), \
             patch.object(build, 'LOCK_PATH', self.output / 'editor.lock'), \
             patch.object(build, 'toolchain', return_value=(Path('editor'), Path('android'))), \
             patch.object(build, 'run'), patch.object(build, 'native'), patch.object(build, 'sync_assets'), patch.object(build, 'prepare'), \
             patch.object(build, 'editor_run', side_effect=editor_result), \
             patch.object(sys, 'argv', ['build.py', 'test', '--test-filter', 'ZKube.Present;ZKube.Missing']), \
             contextlib.redirect_stdout(output):
            with self.assertRaisesRegex(RuntimeError, 'filters matched no cases: ZKube.Missing'):
                build.main()
        self.assertNotIn('passed', output.getvalue())

    def test_nonzero_exit_reads_log_and_requires_completion(self):
        log = self.output / "editor.log"
        def result(*args, **kwargs):
            log.write_text("method started\nerror: incomplete operation\n")
            return subprocess.CompletedProcess(args, -11)
        with patch.object(build.subprocess, "run", side_effect=result):
            with self.assertRaisesRegex(RuntimeError, "incomplete operation"):
                build.editor_run(["unused"], log, {}, lambda: False)
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                build.editor_run(["unused"], log, {}, lambda: True)
            self.assertIn("completed successfully with noisy exit -11", output.getvalue())

    def test_exec_discards_stale_result_and_runs_only_batch_quit(self):
        log = self.output / "exec.log"
        receipt = log.with_suffix(".result.json")
        receipt.write_text(json.dumps({"method": "Example.Run", "status": "ok"}))
        def result(command, **kwargs):
            self.assertFalse(receipt.exists())
            for flag in ("-batchmode", "-nographics", "-quit"):
                self.assertIn(flag, command)
            log.write_text("error: compilation failed\n")
            return subprocess.CompletedProcess(command, 1)
        with patch.object(build.subprocess, "run", side_effect=result):
            with self.assertRaisesRegex(RuntimeError, "compilation failed"):
                build.execute("unused", "StandaloneLinux64", "Example.Run", {}, log)

    def test_sdk_failure_reports_cause_instead_of_unity_stack_frame(self):
        log = self.output / "sdk.log"
        def result(command, **kwargs):
            log.write_text("CommandInvokationFailure: Failed to update Android SDK package list.\n"
                           "UnityEngine.Debug:LogException(Exception)\n")
            return subprocess.CompletedProcess(command, 1)
        with patch.object(build.subprocess, "run", side_effect=result):
            with self.assertRaisesRegex(RuntimeError, "Failed to update Android SDK package list"):
                build.editor_run(["unused"], log, {}, lambda: False)

    def test_missing_test_or_method_report_cannot_satisfy_completion(self):
        path = self.output / "missing.json"
        self.assertFalse(build.completed_method(path, "Example.Run"))
        path.write_text(json.dumps({"method": "Other.Run", "status": "ok"}))
        self.assertFalse(build.completed_method(path, "Example.Run"))


if __name__ == "__main__":
    unittest.main()
