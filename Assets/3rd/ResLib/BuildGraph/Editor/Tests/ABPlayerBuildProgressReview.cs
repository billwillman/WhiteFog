using System;
using System.Collections.Generic;
using System.IO;

namespace ResourceBuildGraph.Tests
{
    internal static class ABPlayerBuildProgressReview
    {
        internal static IEnumerable<string> RunChecks()
        {
            var checks = new List<string>();
            void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); checks.Add(label); }
            string root = Path.GetFullPath("Logs/PCProgress-" + Guid.NewGuid().ToString("N"));
            string project = Path.Combine(root, "Proj"), log = Path.Combine(root, "PlayerBuild.log");
            Directory.CreateDirectory(project);
            DateTime start = DateTime.UtcNow.AddSeconds(-30), now = DateTime.UtcNow;
            var progress = new ABPlayerBuildProgress();
            progress.Refresh(project, now, (_, __) => true);
            Check(!progress.Active && !progress.Succeeded && progress.Title.Contains("尚未开始"), "generated Proj alone is not a started or successful PC build");
            File.WriteAllText(Path.Combine(root, "PLAYER_STARTED.txt"), "PID=42\nSTART_UTC_TICKS=" + start.Ticks + "\nPROCESS_START_UTC_TICKS=" + start.Ticks);
            bool matched = false;
            progress.Refresh(project, now, (pid, ticks) => { matched = pid == 42 && ticks == start.Ticks; return true; });
            Check(matched && progress.Active && progress.Step == 0 && progress.Title.Contains("进行中") && progress.ElapsedSeconds >= 29, "launch identity, explicit running title and elapsed time");
            File.WriteAllText(log, "Start importing Assets/Test.prefab using Guid(abc)\n");
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Step == 1 && progress.Detail == "导入：Assets/Test.prefab", "existing generated project log identifies actual import stage");
            File.AppendAllText(log, "Starting script compila");
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Step == 1, "partial log line is held until complete");
            File.AppendAllText(log, "tion\n");
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Step == 2, "incremental log line restores script compilation stage");
            File.AppendAllText(log, "[ABPublish] Building: Windows x64 Player\n");
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Step == 3 && progress.Active && !progress.Succeeded, "BuildPlayer running never claims completion");
            File.AppendAllText(log, "Start importing Assets/ForBuild.asset using Guid(def)\n[Licensing] secret-marker\n");
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Step == 3 && !progress.Detail.Contains("secret-marker"), "build-time imports retain build phase and unrelated license messages stay hidden");
            progress.Refresh(project, now.AddMinutes(2), (_, __) => true);
            Check(progress.Active && progress.QuietSeconds >= 100 && progress.BytesRead == 0, "quiet log reports elapsed silence without inventing failure or rereading content");
            string success = Path.Combine(root, "PLAYER_SUCCESS.txt"), failure = Path.Combine(root, "PLAYER_FAILED.txt");
            File.WriteAllText(success, "Succeeded\nerrors=0\nvalidation=PASS"); File.SetLastWriteTimeUtc(success, start.AddMinutes(-1));
            progress.Refresh(project, now, (_, __) => true);
            Check(progress.Active && !progress.Succeeded, "old successful run cannot mark current run successful");
            File.AppendAllText(log, "Assets/Bad.cs(1): error CS0246: MissingType\n");
            progress.Refresh(project, now, (_, __) => false);
            Check(progress.Failed && !progress.Active && progress.Detail.Contains("CS0246"), "compiler exit before build entry is reported without requiring failure marker");
            File.SetLastWriteTimeUtc(success, now);
            progress.Refresh(project, now, (_, __) => false);
            Check(progress.Failed && !progress.Succeeded, "success marker without executable and data folder is rejected");
            string player = Path.Combine(root, "Win_Build"); Directory.CreateDirectory(Path.Combine(player, "Game_Data"));
            File.WriteAllBytes(Path.Combine(player, "Game.exe"), new byte[] { 1 });
            progress.Refresh(project, now, (_, __) => false);
            Check(progress.Succeeded && !progress.Active && progress.Step == 4, "clean report plus output artifacts produces completed state");
            double elapsed = progress.ElapsedSeconds;
            progress.Refresh(project, now.AddHours(1), (_, __) => false);
            Check(progress.ElapsedSeconds == elapsed, "completed elapsed time stops increasing");
            File.WriteAllText(success, "Succeeded\nerrors=3\nvalidation=FAILED");
            progress.Refresh(project, now, (_, __) => false);
            Check(progress.Failed && !progress.Succeeded, "Unity Succeeded result with errors is not accepted");
            File.WriteAllText(failure, "SHADER_COMPILE_FAILURE"); File.SetLastWriteTimeUtc(failure, now.AddSeconds(2));
            progress.Refresh(project, now, (_, __) => false);
            Check(progress.Failed && progress.Detail.Contains("SHADER_COMPILE_FAILURE"), "newer explicit failure supersedes success record");
            string next = Path.Combine(root, "Next"), nextProject = Path.Combine(next, "Proj"); Directory.CreateDirectory(nextProject);
            File.WriteAllText(Path.Combine(next, "PLAYER_STARTED.txt"), "PID=84");
            File.SetLastWriteTimeUtc(Path.Combine(next, "PLAYER_STARTED.txt"), start);
            File.WriteAllText(Path.Combine(next, "PlayerBuild.log"), new string('x', ABPlayerBuildProgress.MaximumReadBytes * 2) + "\nStart importing Assets/Latest.asset using Guid(x)\n");
            progress.Refresh(nextProject, now, (_, __) => true);
            Check(progress.Active && !progress.Failed && progress.Step == 1 && progress.Detail.Contains("Latest.asset") && progress.BytesRead <= ABPlayerBuildProgress.MaximumReadBytes, "legacy launch marker, output switch and bounded large-log tail are supported");
            File.WriteAllText(Path.Combine(next, "PlayerBuild.log"), "Starting script compilation\n");
            progress.Refresh(nextProject, now, (_, __) => true);
            Check(progress.Step == 2, "truncated log resets read offset safely");
            progress.Refresh(nextProject, now, (_, __) => false);
            Check(progress.Failed && !progress.ProcessAlive, "dead or reused process identity cannot remain running");
            progress.Refresh(null, now);
            Check(!progress.Active && !progress.Succeeded && progress.ProcessId == 0, "cleared output removes previous build state");
            return checks;
        }
    }
}
