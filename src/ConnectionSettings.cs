using System;
using System.Collections.Generic;
using System.Threading;

namespace SearchToChrome
{
    internal static class ConnectionSettings
    {
        public static void Apply(string sid, string chromePath, bool useGoogle)
        { Apply(sid, chromePath, useGoogle, new WindowsBackend()); }

        public static void Restore(string sid)
        { Restore(sid, new WindowsBackend()); }

        // The public and isolated-test entry points share this complete operation flow.
        internal interface IBackend
        {
            IDisposable EnterOperation();
            PreferencesSnapshot LoadPreferences();
            InstallStatus GetStatus(string sid);
            string GetConfiguredChrome(string sid);
            void ApplyConnection(string sid, string chromePath);
            void RestoreConnection(string sid);
            void SetUseGoogle(bool value);
        }

        internal static void Apply(string sid, string chromePath, bool useGoogle, IBackend backend)
        {
            if (backend == null) throw new ArgumentNullException("backend");
            using (backend.EnterOperation())
            {
                PreferencesSnapshot previousPreferences = backend.LoadPreferences();
                if (previousPreferences == null || previousPreferences.ReadError != null)
                    throw new InvalidOperationException(AppText.Text(
                        "기존 검색 설정을 확인하지 못해 변경하지 않았습니다. ",
                        "No changes were made because the existing search preference could not be verified. ") +
                        (previousPreferences == null ? "" : AppText.Translate(previousPreferences.ReadError)));
                bool previousEngine = previousPreferences.UseGoogle;
                InstallStatus previousStatus = backend.GetStatus(sid);
                if (previousStatus == null)
                    throw new InvalidOperationException(AppText.Text("기존 연결 상태를 확인하지 못해 변경하지 않았습니다.", "No changes were made because the existing connection state could not be verified."));
                bool previouslyActive = previousStatus.Applied;
                string previousChrome = previouslyActive ? backend.GetConfiguredChrome(sid) : null;
                if (previouslyActive && String.IsNullOrWhiteSpace(previousChrome))
                    throw new InvalidOperationException(AppText.Text("기존 Chrome 경로를 확인하지 못해 변경하지 않았습니다.", "No changes were made because the existing Chrome path could not be verified."));

                // The installer owns all failure/rollback handling for this step.
                // Do not retry or compensate an installer failure in this coordinator.
                backend.ApplyConnection(sid, chromePath);
                try
                {
                    // AppPreferences performs strict kind/value readback itself.
                    backend.SetUseGoogle(useGoogle);
                }
                catch (Exception preferenceError)
                {
                    List<string> rollbackErrors = new List<string>();
                    // The failed write may already have committed. Always attempt both rollbacks.
                    try { backend.SetUseGoogle(previousEngine); }
                    catch (Exception ex)
                    {
                        rollbackErrors.Add(AppText.Text("검색 설정 복구 실패: ", "Search preference rollback failed: ") + AppText.Translate(ex.Message));
                    }
                    try
                    {
                        if (previouslyActive) backend.ApplyConnection(sid, previousChrome);
                        else backend.RestoreConnection(sid);
                    }
                    catch (Exception ex)
                    {
                        rollbackErrors.Add(AppText.Text("Windows 연결 복구 실패: ", "Windows connection rollback failed: ") + AppText.Translate(ex.Message));
                    }
                    if (rollbackErrors.Count != 0)
                        throw new InvalidOperationException(AppText.Text(
                            "검색 설정을 저장하지 못했고 이전 상태로의 복구도 끝나지 않았습니다. 원래대로 복구를 다시 실행해 주세요. ",
                            "The search preference could not be saved, and rollback to the previous state is incomplete. Run Restore original again. ") +
                            AppText.Translate(preferenceError.Message) + Environment.NewLine + String.Join(Environment.NewLine, rollbackErrors.ToArray()), preferenceError);
                    throw new InvalidOperationException(AppText.Text(
                        "검색 설정을 저장하지 못해 이전 검색 설정과 Windows 연결로 되돌렸습니다. ",
                        "The search preference could not be saved. The previous search preference and Windows connection were restored. ") +
                        AppText.Translate(preferenceError.Message), preferenceError);
                }
            }
        }

        internal static void Restore(string sid, IBackend backend)
        {
            if (backend == null) throw new ArgumentNullException("backend");
            using (backend.EnterOperation())
            {
                // Restore is intentionally independent of any UI checkbox or unreadable preference.
                // If this step fails, leave preference handling to the next explicit retry.
                backend.RestoreConnection(sid);
                try { backend.SetUseGoogle(false); }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(AppText.Text(
                        "Windows 연결은 복구했지만 Google 검색 설정 초기화를 확인하지 못했습니다. 원래대로 복구를 다시 실행해 주세요. ",
                        "The Windows connection was restored, but resetting the Google search preference could not be verified. Run Restore original again. ") +
                        AppText.Translate(ex.Message), ex);
                }
            }
        }

        private sealed class WindowsBackend : IBackend
        {
            public IDisposable EnterOperation() { return new OperationLock(); }
            public PreferencesSnapshot LoadPreferences() { return AppPreferences.Load(); }
            public InstallStatus GetStatus(string sid) { return Installation.GetStatus(sid); }
            public string GetConfiguredChrome(string sid) { return Installation.GetConfiguredChrome(sid); }
            public void ApplyConnection(string sid, string chromePath) { Installation.Apply(sid, chromePath); }
            public void RestoreConnection(string sid) { Installation.Restore(sid); }
            public void SetUseGoogle(bool value) { AppPreferences.SetUseGoogle(value); }
        }

        internal sealed class OperationLock : IDisposable
        {
            internal const string MutexName = @"Global\TaskbarWebSearch.Install.v1";
            private readonly Mutex mutex;
            private bool held;
            public OperationLock()
            {
                mutex = new Mutex(false, MutexName);
                try
                {
                    try { held = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { held = true; }
                    if (!held) throw new InvalidOperationException(AppText.Text("다른 연결 또는 복구 작업이 진행 중입니다.", "Another connection or restore operation is in progress."));
                }
                catch { mutex.Dispose(); throw; }
            }
            public void Dispose()
            {
                if (held) { mutex.ReleaseMutex(); held = false; }
                mutex.Dispose();
            }
        }
    }
}
