using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuotaPulse
{
    internal sealed class CodexConnection : IDisposable
    {
        private readonly Process process;
        private readonly object sync = new object();
        private readonly Dictionary<int, TaskCompletionSource<IDictionary<string, object>>> requests =
            new Dictionary<int, TaskCompletionSource<IDictionary<string, object>>>();
        private int nextId;
        private bool closed;

        public event Action<IDictionary<string, object>> LoginCompleted;

        internal static IDictionary<string, object> Object(object value) { return value as IDictionary<string, object>; }
        internal static object Get(IDictionary<string, object> value, string key)
        {
            object item;
            return value != null && value.TryGetValue(key, out item) ? item : null;
        }
        internal static string Text(IDictionary<string, object> value, string key)
        {
            return Get(value, key) as string;
        }

        private static string FindCli()
        {
            var windowsApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            // Get the registered desktop package path through PATH when available.
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                try
                {
                    string candidate = Path.Combine(folder.Trim().Trim('"'), "codex.exe");
                    if (Path.IsPathRooted(candidate) && File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            string vendor = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc");
            foreach (string relative in new[] { @"bin\codex.exe", @"codex\codex.exe" })
            {
                string candidate = Path.Combine(vendor, relative);
                if (File.Exists(candidate)) return candidate;
            }
            try
            {
                string[] packages = Directory.GetDirectories(windowsApps, "OpenAI.Codex_*_x64__2p2nqsd0c76g0");
                Array.Sort(packages, StringComparer.OrdinalIgnoreCase);
                for (int i = packages.Length - 1; i >= 0; i--)
                {
                    string candidate = Path.Combine(packages[i], @"app\resources\codex.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            throw new InvalidOperationException("Codex CLI was not found. Install the official Windows Codex CLI and retry.");
        }

        internal CodexConnection(string dataDirectory, string executable)
        {
            string profile = Path.Combine(dataDirectory, "codex-profile");
            Directory.CreateDirectory(profile);
            var start = new ProcessStartInfo(executable ?? FindCli(), "app-server --listen stdio:// -c cli_auth_credentials_store=file")
            {
                WorkingDirectory = dataDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["CODEX_HOME"] = profile;
            foreach (string key in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "OPENAI_BASE_URL", "OPENAI_API_BASE", "CODEX_AUTH_TOKEN", "CHATGPT_BASE_URL", "CODEX_CONFIG", "CODEX_CONFIG_FILE" })
                start.EnvironmentVariables.Remove(key);
            process = new Process { StartInfo = start };
            try
            {
                if (!process.Start()) throw new InvalidOperationException("Could not start Codex CLI.");
                process.BeginErrorReadLine();
                Task.Run((Func<Task>)ReadLoop);
            }
            catch { Dispose(); throw; }
        }

        internal async Task Initialize()
        {
            await Call("initialize", new { clientInfo = new { name = "quotapulse", title = "QuotaPulse", version = "1.0.0" } });
            Send(new { method = "initialized" });
        }

        private void Send(object message)
        {
            lock (sync)
            {
                if (closed) throw new IOException("Codex App Server is disconnected.");
                process.StandardInput.WriteLine(new JavaScriptSerializer().Serialize(message));
                process.StandardInput.Flush();
            }
        }

        internal async Task<IDictionary<string, object>> Call(string method, object parameters = null)
        {
            var completion = new TaskCompletionSource<IDictionary<string, object>>();
            int id;
            lock (sync)
            {
                if (closed) throw new IOException("Codex App Server is disconnected.");
                id = ++nextId;
                requests.Add(id, completion);
            }
            try
            {
                if (parameters == null) Send(new { id = id, method = method });
                else Send(new { id = id, method = method, @params = parameters });
                if (await Task.WhenAny(completion.Task, Task.Delay(18000)) != completion.Task)
                    throw new TimeoutException("Codex App Server did not answer in time.");
                return await completion.Task;
            }
            finally
            {
                lock (sync) requests.Remove(id);
            }
        }

        private async Task ReadLoop()
        {
            try
            {
                string line;
                while ((line = await process.StandardOutput.ReadLineAsync()) != null)
                {
                    IDictionary<string, object> msg;
                    try { msg = Object(new JavaScriptSerializer().DeserializeObject(line)); }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                    string method = Text(msg, "method");
                    object id = Get(msg, "id");
                    if (method == "account/login/completed" && id == null)
                    {
                        var handler = LoginCompleted;
                        if (handler != null) handler(Object(Get(msg, "params")));
                        continue;
                    }
                    if (method != null && id != null)
                    {
                        Send(new { id = id, error = new { code = -32601, message = "This client only reads account limits." } });
                        continue;
                    }
                    if (!(id is int)) continue;
                    TaskCompletionSource<IDictionary<string, object>> completion;
                    lock (sync) requests.TryGetValue((int)id, out completion);
                    if (completion == null) continue;
                    var error = Object(Get(msg, "error"));
                    if (error != null) completion.TrySetException(new RpcFailure(Text(error, "message")));
                    else completion.TrySetResult(Object(Get(msg, "result")));
                }
            }
            catch (Exception) { /* The caller gets a disconnected error; raw responses are not logged. */ }
            finally { FailPending(); }
        }

        private void FailPending()
        {
            TaskCompletionSource<IDictionary<string, object>>[] pending;
            lock (sync) { closed = true; pending = new List<TaskCompletionSource<IDictionary<string, object>>>(requests.Values).ToArray(); }
            foreach (var request in pending) request.TrySetException(new IOException("Codex App Server is disconnected."));
        }

        public void Dispose()
        {
            FailPending();
            try
            {
                if (!process.HasExited)
                {
                    process.StandardInput.Close();
                    if (!process.WaitForExit(1000)) process.Kill();
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            catch (IOException) { }
            finally { process.Dispose(); }
        }
    }

    internal sealed class RpcFailure : Exception
    {
        internal readonly bool RequiresSignIn;
        internal RpcFailure(string message) : base("Codex rejected the request.")
        {
            string text = (message ?? "").ToLowerInvariant();
            RequiresSignIn = text.Contains("not logged in") || text.Contains("not authenticated") ||
                text.Contains("chatgpt authentication") || text.Contains("401 unauthorized") ||
                text.Contains("reauthentication");
        }
    }
}
