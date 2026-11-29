using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using PaperSwitch.Services;
using PaperSwitch.ViewModels;
using Xunit;

namespace PaperSwitch.Tests
{
    public class UpdateServiceTests
    {
        [Fact]
        public void GetCurrentVersion_ShouldReturnValidVersionString()
        {
            var version = UpdateService.Instance.GetCurrentVersion();
            Assert.False(string.IsNullOrWhiteSpace(version));
            Assert.StartsWith("v", version, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("v4.0.0", "v4.1.0", true)]
        [InlineData("v4.0.0", "v4.0.1", true)]
        [InlineData("4.0.0", "v4.0.1", true)]
        [InlineData("v4.0.0", "v5.0.0", true)]
        [InlineData("v4.0.0", "v4.0.0", false)]
        [InlineData("v4.1.0", "v4.0.0", false)]
        [InlineData("v4.0.1", "v4.0.0", false)]
        public void IsNewerVersion_ShouldCompareSemanticVersionsAccurately(string current, string latest, bool expected)
        {
            var result = UpdateService.IsNewerVersion(current, latest);
            Assert.Equal(expected, result);
        }

        [Fact]
        public void MainViewModel_AppVersionBadge_ShouldMatchUpdateServiceVersion()
        {
            var vm = new MainViewModel();
            Assert.Equal(UpdateService.Instance.GetCurrentVersion(), vm.AppVersionBadge);
            Assert.False(vm.IsCheckingUpdate);
            Assert.Equal("🔄 檢查更新", vm.CheckUpdateButtonText);
        }

        [Fact]
        public void BuildUpdaterScript_IncludesUtf8CodePageEscapesPercentAndChecksErrorLevel()
        {
            string script = UpdateService.BuildUpdaterScript(
                999999,
                @"D:\桌面 100%\工具\PaperSwitch.exe",
                @"C:\Users\測試\AppData\Local\PaperSwitch\updates\new_100%.exe",
                "v4.9.0",
                launchAfterUpdate: false);

            Assert.Contains("chcp 65001 >nul", script);
            Assert.Contains(@"D:\桌面 100%%\工具\PaperSwitch.exe", script);
            Assert.Contains(@"new_100%%.exe", script);
            Assert.Contains("if not errorlevel 1 goto backup_ok", script);
            Assert.Contains("if not errorlevel 1 goto install_ok", script);
            Assert.Contains(":rollback", script);
            Assert.DoesNotContain("start \"\"", script);
        }

        [Fact]
        public void UpdaterScript_ChinesePathWithPercent_ReplacesExecutableAndUpdatesVersion()
        {
            string root = Path.Combine(Path.GetTempPath(), $"PaperSwitch_中文更新 100%_{Guid.NewGuid():N}");
            string appDir = Path.Combine(root, "我的工具箱");
            string updateDir = Path.Combine(root, "下載暫存");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(updateDir);

            try
            {
                string currentExe = Path.Combine(appDir, "PaperSwitch.exe");
                string downloadedExe = Path.Combine(updateDir, "PaperSwitch-v4.9.0-Standalone.exe");
                string versionFile = Path.Combine(appDir, "version.txt");
                string scriptPath = Path.Combine(updateDir, "apply_test.cmd");

                File.WriteAllText(currentExe, "OLD-BINARY-4.8.1", Encoding.UTF8);
                File.WriteAllText(downloadedExe, "NEW-BINARY-4.9.0", Encoding.UTF8);
                File.WriteAllText(versionFile, "v4.8.1", Encoding.UTF8);

                string script = UpdateService.BuildUpdaterScript(999999, currentExe, downloadedExe, "v4.9.0", launchAfterUpdate: false);
                File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                RunBatchScript(scriptPath, updateDir);

                Assert.Equal("NEW-BINARY-4.9.0", File.ReadAllText(currentExe, Encoding.UTF8));
                Assert.Equal("v4.9.0", File.ReadAllText(versionFile, Encoding.UTF8).Trim());
                Assert.False(File.Exists(currentExe + ".bak"));
                Assert.False(File.Exists(downloadedExe));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Fact]
        public void UpdaterScript_LockedCurrentExecutable_AbortsWithoutFakeVersionUpgrade()
        {
            string root = Path.Combine(Path.GetTempPath(), $"PaperSwitch_鎖檔測試_{Guid.NewGuid():N}");
            string appDir = Path.Combine(root, "工具目錄");
            string updateDir = Path.Combine(root, "更新暫存");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(updateDir);

            try
            {
                string currentExe = Path.Combine(appDir, "PaperSwitch.exe");
                string downloadedExe = Path.Combine(updateDir, "PaperSwitch-v4.9.0-Standalone.exe");
                string versionFile = Path.Combine(appDir, "version.txt");
                string scriptPath = Path.Combine(updateDir, "apply_locked.cmd");

                File.WriteAllText(currentExe, "OLD-BINARY-LOCKED", Encoding.UTF8);
                File.WriteAllText(downloadedExe, "NEW-BINARY-4.9.0", Encoding.UTF8);
                File.WriteAllText(versionFile, "v4.8.1", Encoding.UTF8);

                string script = UpdateService.BuildUpdaterScript(999999, currentExe, downloadedExe, "v4.9.0", launchAfterUpdate: false);
                File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                using (var exclusiveLock = new FileStream(currentExe, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    RunBatchScript(scriptPath, updateDir);
                }

                // 鎖檔導致替換失敗時，不得假升級 version.txt，且原執行檔內容必須維持不變
                Assert.Equal("v4.8.1", File.ReadAllText(versionFile, Encoding.UTF8).Trim());
                Assert.Equal("OLD-BINARY-LOCKED", File.ReadAllText(currentExe, Encoding.UTF8));
                Assert.True(File.Exists(downloadedExe));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static void RunBatchScript(string scriptPath, string workingDirectory)
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.NotNull(proc);
            Assert.True(proc!.WaitForExit(20000), "更新批次腳本執行逾時");
        }
    }
}