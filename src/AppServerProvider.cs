using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuotaPulse
{
    internal sealed class AppServerProvider : IDisposable
    {
        private readonly string directory, executable, cachePath;
        private readonly Action<QuotaReading> publish;
        private readonly Action<string, bool> report;
        private CodexConnection connection;
        private bool disposed, busy, queued, needsLogin;
        private string loginId;
        private DateTime deadline;
        private const string LoginStatus = "sign-in required - choose Sign in";
        internal bool IsBusy { get { return busy; } }
        internal bool AccountFlowProtected { get { return loginId != null; } }

        internal AppServerProvider(string directory, string executable, Action<QuotaReading> publish, Action<string, bool> report)
        {
            this.directory = directory;
            this.executable = executable;
            this.publish = publish;
            this.report = report;
            cachePath = Path.Combine(directory, "last-reading.json");
        }

        internal QuotaReading CachedReading()
        {
            try { return QuotaReading.FromSnapshot(QuotaJson.Load<QuotaSnapshot>(cachePath, 32768)); }
            catch { return null; }
        }

        private void Save(QuotaSnapshot snapshot)
        {
            try
            {
                var serializer = new JavaScriptSerializer();
                serializer.RegisterConverters(new JavaScriptConverter[] { new SnapshotCacheConverter() });
                QuotaJson.Save(cachePath, serializer.DeserializeObject(serializer.Serialize(snapshot)));
            }
            catch (Exception e) { QuotaDiagnostics.Log("cache", e); }
        }

        private async Task Connect()
        {
            if (connection != null) return;
            var ui = SynchronizationContext.Current;
            var server = new CodexConnection(directory, executable);
            connection = server;
            server.LoginCompleted += message =>
            {
                if (disposed) return;
                ui.Post(delegate
                {
                    if (disposed || server != connection || loginId == null || loginId != CodexConnection.Text(message, "loginId")) return;
                    loginId = null;
                    if (object.Equals(CodexConnection.Get(message, "success"), true))
                    {
                        needsLogin = false;
                        RefreshNow(true);
                    }
                    else { needsLogin = true; report(LoginStatus, true); }
                }, null);
            };
            try { await server.Initialize(); }
            catch { Disconnect(); throw; }
        }

        internal void Start() { RefreshNow(false); }

        internal async void RefreshNow(bool manual)
        {
            if (disposed || AccountFlowProtected) return;
            if (busy) { queued |= manual; return; }
            busy = true;
            try
            {
                report("refreshing limits", false);
                await Connect();
                if (disposed) return;
                var response = await connection.Call("account/read", new { refreshToken = false });
                if (disposed) return;
                var account = CodexConnection.Object(CodexConnection.Get(response, "account"));
                needsLogin = CodexConnection.Text(account, "type") != "chatgpt";
                if (needsLogin) { report(LoginStatus, manual); return; }
                var limits = await connection.Call("account/rateLimits/read");
                if (disposed) return;
                var snapshot = QuotaSnapshot.Parse(limits, CodexConnection.Text(account, "planType"));
                var reading = QuotaReading.FromSnapshot(snapshot);
                if (reading == null) { report("refresh failed - weekly limit unavailable", manual); return; }
                Save(snapshot);
                publish(reading);
                report("live", manual);
            }
            catch (RpcFailure failure)
            {
                needsLogin = failure.RequiresSignIn;
                if (!disposed) report(needsLogin ? LoginStatus : "refresh failed - retry scheduled", manual);
            }
            catch (Exception ex)
            {
                Disconnect();
                if (!disposed) report(ex is InvalidOperationException && ex.Message.StartsWith("Codex CLI was not found")
                    ? "refresh failed - Codex CLI missing" : "refresh failed - retry scheduled", manual);
            }
            finally
            {
                busy = false;
                if (queued && !disposed) { queued = false; RefreshNow(true); }
            }
        }

        internal void ShowAccountWindow()
        {
            try { Process.Start(new ProcessStartInfo("https://chatgpt.com/settings/usage") { UseShellExecute = true }); }
            catch { report("Could not open your browser", true); }
        }

        internal void AccountAction()
        {
            if (needsLogin || AccountFlowProtected) ToggleLogin();
            else ShowAccountWindow();
        }

        internal void CheckLoginTimeout()
        {
            if (loginId != null && DateTime.UtcNow >= deadline) ToggleLogin();
        }

        internal async void ToggleLogin()
        {
            if (disposed || busy) return;
            busy = true;
            try
            {
                if (loginId != null)
                {
                    string id = loginId;
                    loginId = null;
                    await connection.Call("account/login/cancel", new { loginId = id });
                    queued = true;
                    return;
                }
                await Connect();
                if (disposed) return;
                var result = await connection.Call("account/login/start", new { type = "chatgpt" });
                if (disposed) return;
                loginId = CodexConnection.Text(result, "loginId");
                Uri url;
                if (string.IsNullOrEmpty(loginId) || !Uri.TryCreate(CodexConnection.Text(result, "authUrl"), UriKind.Absolute, out url) ||
                    url.Scheme != Uri.UriSchemeHttps || url.Port != 443 || url.UserInfo.Length != 0 ||
                    (url.Host != "auth.openai.com" && url.Host != "chatgpt.com" && url.Host != "auth0.openai.com"))
                    throw new InvalidOperationException();
                deadline = DateTime.UtcNow.AddMinutes(10);
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                report("Finish browser sign-in", true);
            }
            catch
            {
                loginId = null;
                needsLogin = true;
                Disconnect();
                if (!disposed) report("sign-in required - please retry", true);
            }
            finally
            {
                busy = false;
                if (queued && !disposed) { queued = false; RefreshNow(true); }
            }
        }

        private void Disconnect()
        {
            var current = connection;
            connection = null;
            if (current != null) current.Dispose();
        }

        public void Dispose()
        {
            disposed = true;
            Disconnect();
        }

        private sealed class SnapshotCacheConverter : JavaScriptConverter
        {
            public override IEnumerable<Type> SupportedTypes { get { return new[] { typeof(QuotaSnapshot), typeof(QuotaWindow) }; } }
            public override IDictionary<string, object> Serialize(object value, JavaScriptSerializer serializer)
            {
                var state = value as QuotaSnapshot;
                if (state != null)
                    return new Dictionary<string, object> { { "Windows", state.Windows }, { "Plan", state.Plan }, { "Credits", state.Credits },
                        { "BankedResets", state.BankedResets }, { "ObservedEpoch", state.ObservedEpoch } };
                var limit = (QuotaWindow)value;
                return new Dictionary<string, object> { { "Minutes", limit.Minutes }, { "RemainingPercent", limit.RemainingPercent }, { "ResetEpoch", limit.ResetEpoch } };
            }
            public override object Deserialize(IDictionary<string, object> data, Type type, JavaScriptSerializer serializer)
            {
                throw new NotSupportedException();
            }
        }
    }
}
