using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WhiteFog.Tests
{
    [InitializeOnLoad]
    public static class SoftKittyJobsLifetimeRegression
    {
        private const string Flag = "WhiteFog.Tests.JobsLifetime";
        private const string Key = "WhiteFog.Tests.SameName";
        private static int firstCalls, replacementCalls;

        static SoftKittyJobsLifetimeRegression() => EditorApplication.playModeStateChanged += OnPlayMode;

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the jobs regression in batch mode.");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        private static void First(ref SoftKittyJob job) => firstCalls++;
        private static void Replacement(ref SoftKittyJob job)
        {
            Check(job.uid == Key && job.GetArg("value") != null, "Replacement lost its name or argument.");
            replacementCalls++;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Start(JobCallback callback)
        {
            var value = new object();
            SoftKittyJobs.StartJob(Key, callback, new Arg("value", value));
            return new WeakReference(value);
        }

        private static bool Collected(WeakReference reference)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return !reference.IsAlive;
        }

        private static async Task AdvanceFrame()
        {
            var frame = Time.frameCount;
            do { await Task.Yield(); } while (Time.frameCount == frame);
        }

        private static async void OnPlayMode(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Flag, false)) return;
            SessionState.EraseBool(Flag);
            try
            {
                var original = SceneManager.GetActiveScene();
                var temporary = SceneManager.CreateScene("JobsLifetimeRegression");
                SceneManager.SetActiveScene(temporary);
                var previous = Start(First);
                var active = Start(Replacement);
                int runners = UnityEngine.Object.FindObjectsOfType<SoftKittyJobObj>().Count(r => r.gameObject.scene == temporary);
                Check(runners == 1, "Starting a job twice created two runners.");
                await AdvanceFrame();
                await AdvanceFrame();
                Check(firstCalls == 0 && replacementCalls > 0, "Wrong callback ran after replacement.");
                Check(Collected(previous) && !Collected(active), "Same-name replacement retained the wrong payload.");

                Check(SoftKittyJobs.EndJob(Key), "Could not end the named job.");
                var restarted = Start(Replacement);
                await AdvanceFrame();
                await AdvanceFrame();
                Check(SoftKittyJobs.isJobExist(Key) && Collected(active), "Destroying the old runner affected the restarted job.");
                SceneManager.SetActiveScene(original);
                var unload = SceneManager.UnloadSceneAsync(temporary);
                while (!unload.isDone) await Task.Yield();
                await AdvanceFrame();
                Check(!SoftKittyJobs.jobDic.ContainsKey(Key) && Collected(restarted), "Unloading retained the last argument or registry entry.");

                var noCallback = Start(null);
                await AdvanceFrame();
                await AdvanceFrame();
                Check(!SoftKittyJobs.jobDic.ContainsKey(Key) && Collected(noCallback), "A job without a callback stayed registered.");
                Debug.Log("JOBS_LIFETIME passed: one runner, replacement callback only, same-frame restart survived, all four payloads collected.");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
