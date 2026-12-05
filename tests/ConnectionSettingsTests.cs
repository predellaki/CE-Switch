using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace SearchToChrome
{
    internal static class ConnectionSettingsTests
    {
        private const string Sid = "S-1-5-21-test";
        private const string OldChrome = @"C:\Previous\chrome.exe";
        private const string NewChrome = @"C:\Current\chrome.exe";
        private static int passed;
        private static void Check(bool value, string name)
        { if (!value) throw new Exception("FAIL " + name); passed++; Console.WriteLine("PASS " + name); }

        public static int Main()
        {
            try
            {
                AppText.Language = "en";
                TestApply(false); TestApply(true);
                TestActiveEngineChanges(); TestPreflight(); TestInstallerFailure();
                TestPreferenceRollback(false, false); TestPreferenceRollback(false, true);
                TestPreferenceRollback(true, false); TestPreferenceRollback(true, true);
                TestRollbackFailures(); TestRestore(); TestRestoreFailures(); TestUpdateChoices(); TestUpdateFailures(); TestRepairedIntentRollback(); TestSharedMutex();
                Console.WriteLine("TOTAL " + passed + " PASS"); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        private sealed class FakeBackend : ConnectionSettings.IBackend
        {
            public bool Active, ConfiguredIntent, Google, Held, UpdateBlocked;
            public string Chrome = OldChrome, Language = "ko", ReadError, UpdateReadError;
            public int ApplyCount, RestoreCount, WriteCount, UpdateCount;
            public readonly List<string> Calls = new List<string>();
            public readonly Dictionary<int, Exception> ApplyFailures = new Dictionary<int, Exception>();
            public readonly Dictionary<int, Exception> RestoreFailures = new Dictionary<int, Exception>();
            public readonly Dictionary<int, Exception> WriteFailures = new Dictionary<int, Exception>();
            public readonly HashSet<int> CommitBeforeWriteFailure = new HashSet<int>();
            public readonly Dictionary<int, Exception> UpdateFailures = new Dictionary<int, Exception>();
            public readonly HashSet<int> CommitBeforeUpdateFailure = new HashSet<int>();
            public IDisposable EnterOperation()
            {
                if (Held) throw new Exception("fake lock already held");
                Held = true; Calls.Add("lock"); return new Unlock(this);
            }
            private sealed class Unlock : IDisposable
            {
                private readonly FakeBackend owner;
                public Unlock(FakeBackend owner) { this.owner = owner; }
                public void Dispose() { owner.Calls.Add("unlock"); owner.Held = false; }
            }
            private void Record(string value) { if (!Held) throw new Exception("operation escaped mutex"); Calls.Add(value); }
            public PreferencesSnapshot LoadPreferences()
            { Record("load"); return new PreferencesSnapshot { UseGoogle = Google, Language = Language, ReadError = ReadError }; }
            public InstallStatus GetStatus(string sid)
            { Record("status"); return new InstallStatus { Applied = Active, Configured = Active || ConfiguredIntent, CanApply = !Active, CanRestore = Active || ConfiguredIntent }; }
            public string GetConfiguredChrome(string sid) { Record("chrome"); return Chrome; }
            public void ApplyConnection(string sid, string chromePath)
            {
                Record("apply:" + chromePath); ApplyCount++;
                Exception error; if (ApplyFailures.TryGetValue(ApplyCount, out error)) throw error;
                Active = true; ConfiguredIntent = true; Chrome = chromePath;
            }
            public void RestoreConnection(string sid)
            {
                Record("restore"); RestoreCount++;
                Exception error; if (RestoreFailures.TryGetValue(RestoreCount, out error)) throw error;
                Active = false; ConfiguredIntent = false;
            }
            public void SetUseGoogle(bool value)
            {
                Record("engine:" + value); WriteCount++;
                Exception error;
                if (WriteFailures.TryGetValue(WriteCount, out error))
                { if (CommitBeforeWriteFailure.Contains(WriteCount)) Google = value; throw error; }
                Google = value;
            }
            public UpdateBlockStatus GetUpdateBlockStatus(string sid)
            { Record("update-status"); return new UpdateBlockStatus { Blocked=UpdateBlocked, CanRestore=UpdateBlocked, ReadError=UpdateReadError }; }
            public void ApplyUpdateBlock(string sid, bool blocked)
            {
                Record("update:"+blocked); UpdateCount++;
                Exception error;
                if(UpdateFailures.TryGetValue(UpdateCount,out error))
                {if(CommitBeforeUpdateFailure.Contains(UpdateCount))UpdateBlocked=blocked;throw error;}
                UpdateBlocked=blocked;
            }
            public void RestoreUpdateBlock(string sid) { ApplyUpdateBlock(sid,false); }
        }

        private static Exception Failure(Action action)
        {
            try { action(); } catch (Exception ex) { return ex; }
            throw new Exception("Expected operation failure was reported as success");
        }
        private static void Released(FakeBackend backend)
        { Check(!backend.Held && backend.Calls[backend.Calls.Count - 1] == "unlock", "complete operation releases mutex"); }

        private static void TestApply(bool google)
        {
            FakeBackend backend = new FakeBackend { Language = "en" };
            ConnectionSettings.Apply(Sid, NewChrome, google, backend);
            Check(backend.Active && backend.Chrome == NewChrome && backend.Google == google, "Connect applies Chrome and chosen engine " + google);
            Check(backend.Calls.IndexOf("apply:" + NewChrome) < backend.Calls.IndexOf("engine:" + google), "engine commit follows successful connection");
            Check(backend.Language == "en" && backend.ApplyCount == 1 && backend.WriteCount == 1, "apply preserves language and writes engine once");
            Released(backend);
        }

        private static void TestActiveEngineChanges()
        {
            FakeBackend backend = new FakeBackend { Active = true, Google = false };
            ConnectionSettings.Apply(Sid, NewChrome, true, backend);
            Check(backend.Active && backend.Google && backend.Chrome == NewChrome, "already-active connection can apply Google");
            ConnectionSettings.Apply(Sid, NewChrome, false, backend);
            Check(backend.Active && !backend.Google, "already-active connection can apply Bing");
            Check(backend.Language == "ko", "reapplying engines does not change language");
            Released(backend);
        }

        private static void TestPreflight()
        {
            FakeBackend unreadable = new FakeBackend { ReadError = "Read failed", Active = true, Google = true };
            Exception ex = Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, false, unreadable); });
            Check(ex.Message.Contains("No changes") && unreadable.ApplyCount == 0 && unreadable.WriteCount == 0 && unreadable.RestoreCount == 0, "preference read error fails before every mutation");
            Check(unreadable.Active && unreadable.Google, "preflight failure preserves applied state"); Released(unreadable);
            FakeBackend missingPath = new FakeBackend { Active = true, Chrome = null };
            Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, true, missingPath); });
            Check(missingPath.ApplyCount == 0 && missingPath.WriteCount == 0, "missing previous active Chrome path fails without mutation"); Released(missingPath);
        }

        private static void TestInstallerFailure()
        {
            foreach (Exception installerError in new Exception[] { new InvalidOperationException("installer rollback already handled"), new OperationCanceledException("cancelled") })
            {
                FakeBackend backend = new FakeBackend { Google = true };
                backend.ApplyFailures[1] = installerError;
                Exception actual = Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, false, backend); });
                Check(Object.ReferenceEquals(actual, installerError), "installer failure/cancellation propagates unchanged");
                Check(backend.WriteCount == 0 && backend.RestoreCount == 0 && backend.ApplyCount == 1 && backend.Google, "installer failure triggers no coordinator compensation or engine write"); Released(backend);
            }
        }

        private static void TestPreferenceRollback(bool wasActive, bool committed)
        {
            FakeBackend backend = new FakeBackend { Active = wasActive, Google = false, Chrome = OldChrome, Language = "en" };
            Exception writeError = new InvalidOperationException("preference write/readback failed");
            backend.WriteFailures[1] = writeError;
            if (committed) backend.CommitBeforeWriteFailure.Add(1);
            Exception ex = Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, true, backend); });
            Check(Object.ReferenceEquals(ex.InnerException, writeError) && ex.Message.Contains("were restored"), "preference failure reports rollback instead of success: active=" + wasActive + ", committed=" + committed);
            Check(backend.Active == wasActive && !backend.Google, "failed or partially committed write restores both applied settings");
            Check(wasActive ? backend.Chrome == OldChrome && backend.ApplyCount == 2 && backend.RestoreCount == 0 : backend.ApplyCount == 1 && backend.RestoreCount == 1, "rollback chooses prior Chrome path or original Windows connection");
            Check(backend.WriteCount == 2 && backend.Language == "en", "rollback restores prior engine and preserves language"); Released(backend);
        }

        private static void TestRollbackFailures()
        {
            FakeBackend prefRollback = new FakeBackend();
            prefRollback.WriteFailures[1] = new Exception("initial write"); prefRollback.CommitBeforeWriteFailure.Add(1);
            prefRollback.WriteFailures[2] = new Exception("rollback write");
            Exception ex = Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, true, prefRollback); });
            Check(ex.Message.Contains("rollback to the previous state is incomplete") && ex.Message.Contains("Search preference rollback failed"), "preference rollback failure is explicit");
            Check(prefRollback.RestoreCount == 1 && !prefRollback.Active, "Windows rollback still runs after preference rollback failure"); Released(prefRollback);
            FakeBackend bothFail = new FakeBackend { Active = true };
            bothFail.WriteFailures[1] = new Exception("initial write"); bothFail.WriteFailures[2] = new Exception("rollback write"); bothFail.ApplyFailures[2] = new Exception("rollback connection");
            ex = Failure(delegate { ConnectionSettings.Apply(Sid, NewChrome, true, bothFail); });
            Check(ex.Message.Contains("Search preference rollback failed") && ex.Message.Contains("Windows connection rollback failed"), "both rollback failures remain visible"); Released(bothFail);
        }

        private static void TestRestore()
        {
            foreach (bool google in new bool[] { false, true })
            {
                FakeBackend backend = new FakeBackend { Active = true, Google = google, Language = "en" };
                ConnectionSettings.Restore(Sid, backend);
                Check(!backend.Active && !backend.Google && backend.Language == "en", "Restore clears connection and engine regardless of old checkbox " + google);
                Check(backend.Calls.IndexOf("restore") < backend.Calls.IndexOf("engine:False"), "engine reset follows Windows restoration");
                ConnectionSettings.Restore(Sid, backend);
                Check(!backend.Active && !backend.Google && backend.RestoreCount == 2 && backend.WriteCount == 2, "repeated restore still resets engine and succeeds"); Released(backend);
            }
            FakeBackend unreadable = new FakeBackend { Google = true, ReadError = "corrupt" };
            ConnectionSettings.Restore(Sid, unreadable);
            Check(!unreadable.Google && !unreadable.Calls.Contains("load"), "restore can reset engine even when old preference cannot be read"); Released(unreadable);
        }

        private static void TestRestoreFailures()
        {
            FakeBackend windowsFailure = new FakeBackend { Active = true, Google = true };
            Exception error = new OperationCanceledException("restore failed/cancelled"); windowsFailure.RestoreFailures[1] = error;
            Exception actual = Failure(delegate { ConnectionSettings.Restore(Sid, windowsFailure); });
            Check(Object.ReferenceEquals(actual, error) && windowsFailure.WriteCount == 0 && windowsFailure.Google, "failed Windows restore preserves engine and original failure"); Released(windowsFailure);
            foreach (bool committed in new bool[] { false, true })
            {
                FakeBackend engineFailure = new FakeBackend { Active = true, Google = true };
                engineFailure.WriteFailures[1] = new Exception("reset failed");
                if (committed) engineFailure.CommitBeforeWriteFailure.Add(1);
                Exception ex = Failure(delegate { ConnectionSettings.Restore(Sid, engineFailure); });
                Check(!engineFailure.Active && ex.Message.Contains("Windows connection was restored") && ex.Message.Contains("Run Restore original again"), "engine-reset failure reports partial restoration, committed=" + committed);
                ConnectionSettings.Restore(Sid, engineFailure);
                Check(!engineFailure.Active && !engineFailure.Google && engineFailure.Language == "ko", "restore retry completes after Windows is already restored"); Released(engineFailure);
            }
        }

        private static void TestUpdateChoices()
        {
            foreach(bool google in new bool[]{false,true})
            foreach(bool block in new bool[]{false,true})
            {
                FakeBackend backend=new FakeBackend {Language="en"};
                ConnectionSettings.Apply(Sid,NewChrome,google,block,backend);
                Check(backend.Active && backend.Google==google && backend.UpdateBlocked==block,"Connect commits both checkbox selections: "+google+"/"+block);
                Check(backend.Calls.IndexOf("engine:"+google)<backend.Calls.IndexOf("update:"+block),"update policy follows engine commit");
                ConnectionSettings.Restore(Sid,backend);
                Check(!backend.Active && !backend.Google && !backend.UpdateBlocked && backend.Language=="en","Restore resets connection, engine and update choice");
                Released(backend);
            }
            FakeBackend blocked=new FakeBackend {Active=true,UpdateBlocked=true};
            ConnectionSettings.Apply(Sid,NewChrome,false,false,blocked);
            Check(!blocked.UpdateBlocked && blocked.Active,"unchecked Connect restores earlier update configuration while retaining Chrome");
        }

        private static void TestUpdateFailures()
        {
            FakeBackend unreadable=new FakeBackend {Active=true,UpdateReadError="snapshot read failed"};
            Failure(delegate{ConnectionSettings.Apply(Sid,NewChrome,true,true,unreadable);});
            Check(unreadable.ApplyCount==0 && unreadable.WriteCount==0 && unreadable.UpdateCount==0,"unreadable update snapshot stops before mutation");
            foreach(bool previousBlock in new bool[]{false,true})
            foreach(bool committed in new bool[]{false,true})
            {
                FakeBackend backend=new FakeBackend {Active=true,Google=false,UpdateBlocked=previousBlock,Chrome=OldChrome};
                backend.UpdateFailures[1]=new Exception("effective policy verification failed");
                if(committed)backend.CommitBeforeUpdateFailure.Add(1);
                Exception ex=Failure(delegate{ConnectionSettings.Apply(Sid,NewChrome,true,!previousBlock,backend);});
                Check(ex.Message.Contains("were restored") && backend.Active && backend.Chrome==OldChrome,"failed update application preserves prior configured Chrome");
                Check(!backend.Google && backend.UpdateBlocked==previousBlock && backend.Language=="ko","failed update application restores both preferences even after commit "+committed);
                Released(backend);
            }
            FakeBackend rollback=new FakeBackend {Active=true};
            rollback.UpdateFailures[1]=new Exception("block failed");rollback.UpdateFailures[2]=new Exception("unblock rollback failed");
            Exception error=Failure(delegate{ConnectionSettings.Apply(Sid,NewChrome,true,true,rollback);});
            Check(error.Message.Contains("Update setting rollback failed") && error.Message.Contains("incomplete"),"update rollback failure stays visible");
            Check(!rollback.Google && rollback.Chrome==OldChrome,"other rollback steps still execute when update rollback fails");
            FakeBackend restore=new FakeBackend {Active=true,Google=true,UpdateBlocked=true};
            restore.UpdateFailures[1]=new Exception("original update policy restore failed");
            error=Failure(delegate{ConnectionSettings.Restore(Sid,restore);});
            Check(!restore.Active && restore.UpdateBlocked && restore.Google && error.Message.Contains("Run Restore original again"),"partial update restore preserves retry and reports failure");
            ConnectionSettings.Restore(Sid,restore);
            Check(!restore.UpdateBlocked && !restore.Google && !restore.Active,"restoring again finishes pending update and engine reset");
        }

        private static void TestRepairedIntentRollback()
        {
            FakeBackend backend=new FakeBackend {Active=false,ConfiguredIntent=true,Google=true,Chrome=OldChrome};
            backend.UpdateFailures[1]=new Exception("block verification failed");
            Failure(delegate{ConnectionSettings.Apply(Sid,NewChrome,false,true,backend);});
            Check(backend.Active && backend.ConfiguredIntent && backend.Chrome==OldChrome && backend.RestoreCount==0,"repairable configured intent is not mistaken for an unconfigured connection during rollback");
            Check(backend.Google && !backend.UpdateBlocked,"repaired intent rollback preserves previous engine and update state");
            Released(backend);
        }

        private static void TestSharedMutex()
        {
            Type installerLock = typeof(Installation).GetNestedType("OperationLock", BindingFlags.NonPublic);
            using (new ConnectionSettings.OperationLock())
            {
                using ((IDisposable)Activator.CreateInstance(installerLock, true))
                    Check(true, "coordinator and installer mutex are reentrant on the same thread");
                bool rejected = false; Exception unexpected = null;
                Thread other = new Thread(delegate()
                {
                    try { using ((IDisposable)Activator.CreateInstance(installerLock, true)) { } }
                    catch (TargetInvocationException ex) { if (ex.InnerException is InvalidOperationException) rejected = true; else unexpected = ex; }
                    catch (Exception ex) { unexpected = ex; }
                });
                other.Start(); Check(other.Join(5000), "competing mutex test terminates promptly");
                Check(unexpected == null && rejected, "outer coordinator lock blocks installer on a different thread");
            }
            using (new ConnectionSettings.OperationLock()) Check(true, "coordinator mutex is available after disposal");
        }
    }
}
