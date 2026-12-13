using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DesktopDisplayBoard.Services
{
    /// <summary>A problem worded so it can be shown to the person.</summary>
    public class DropboxException : Exception
    {
        public DropboxException(string message) : base(message) { }
    }

    /// <summary>
    /// The few Dropbox calls behind one-click invites: share the team folder, add a teammate,
    /// and put the folder into the teammate's Dropbox. Signs in through the browser with PKCE.
    /// The access token stays in memory only; nothing is saved to disk.
    /// </summary>
    public class DropboxClient
    {
        /// <summary>From the Dropbox App Console. Empty turns the whole feature off.</summary>
        private const string BuiltInAppKey = "19t6yu1bf633c1f";
        public const string RedirectUri = "http://localhost:53682/";

        public static string AppKey => Environment.GetEnvironmentVariable("PERCHY_DROPBOX_APP_KEY") ?? BuiltInAppKey;
        public static bool IsConfigured => !string.IsNullOrWhiteSpace(AppKey);

        private readonly HttpClient _http;
        private readonly Action<string> _openBrowser;
        private string _token;
        private DateTime _expires;
        private HttpListener _listener;

        public DropboxClient(Action<string> openBrowser, HttpMessageHandler handler = null)
        {
            _openBrowser = openBrowser;
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
        }

        /// <summary>Shares the folder (if it isn't yet) and adds this person as an editor. Returns the shared folder id.</summary>
        public async Task<string> InviteAsync(string dropboxPath, string email)
        {
            await SignInAsync();
            string id = await ShareAsync(dropboxPath);
            await CallAsync("sharing/add_folder_member", new
            {
                shared_folder_id = id,
                members = new[] { new { member = new Dictionary<string, string> { [".tag"] = "email", ["email"] = email }, access_level = "editor" } }
            });
            return id;
        }

        /// <summary>Adds a folder that was shared with this person to their Dropbox.</summary>
        public async Task MountAsync(string sharedFolderId)
        {
            await SignInAsync();
            var (ok, body) = await PostAsync("sharing/mount_folder", new { shared_folder_id = sharedFolderId });
            if (ok || body.Contains("already_mounted")) return;
            if (body.Contains("access_error"))
                throw new DropboxException("That Dropbox account wasn't invited. Sign in with the email your manager added.");
            if (body.Contains("insufficient_quota"))
                throw new DropboxException("Your Dropbox is too full to add the team folder.");
            throw Failed(body);
        }

        private async Task<string> ShareAsync(string path)
        {
            var (ok, body) = await PostAsync("sharing/share_folder", new { path });
            using var doc = Parse(body);
            var root = doc.RootElement;
            if (!ok)
            {
                // shared before: the error carries the folder's id
                if (root.TryGetProperty("error", out var e) && e.TryGetProperty("bad_path", out var p)
                    && p.TryGetProperty("shared_folder_id", out var shared)) return shared.GetString();
                throw Failed(body);
            }
            if (root.TryGetProperty("shared_folder_id", out var id)) return id.GetString();

            // big folders are shared in the background
            string job = root.GetProperty("async_job_id").GetString();
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(1000);
                var status = await CallAsync("sharing/check_share_job_status", new { async_job_id = job });
                using var s = Parse(status);
                if (s.RootElement.TryGetProperty("shared_folder_id", out var done)) return done.GetString();
                if (s.RootElement.GetProperty(".tag").GetString() == "failed") throw Failed(status);
            }
            throw new DropboxException("Dropbox is still sharing the folder. Try again in a minute.");
        }

        private async Task<string> CallAsync(string route, object arg)
        {
            var (ok, body) = await PostAsync(route, arg);
            return ok ? body : throw Failed(body);
        }

        private async Task<(bool ok, string body)> PostAsync(string route, object arg)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.dropboxapi.com/2/" + route);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            req.Content = new StringContent(JsonSerializer.Serialize(arg), Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req);
            return (res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        }

        private static JsonDocument Parse(string body)
        {
            try { return JsonDocument.Parse(body); }
            catch (JsonException) { throw Failed(body); }
        }

        private static DropboxException Failed(string body)
        {
            string why = body;
            try { using var d = JsonDocument.Parse(body); why = d.RootElement.GetProperty("error_summary").GetString(); }
            catch { }
            why = (why ?? "").Trim().TrimEnd('.', '/');
            return new DropboxException("Dropbox said no: " + (why.Length > 120 ? why.Substring(0, 120) : why));
        }

        // ── sign in ─────────────────────────────────────────────────────

        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static string Random()
        {
            var bytes = new byte[48];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            return Base64Url(bytes);
        }

        private async Task SignInAsync()
        {
            if (_token != null && DateTime.UtcNow < _expires) return;

            string verifier = Random(), state = Random(), challenge;
            using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            try { _listener?.Close(); } catch { } // an earlier sign-in that was abandoned
            var listener = _listener = new HttpListener();
            listener.Prefixes.Add(RedirectUri);
            string code;
            try
            {
                listener.Start();
                _openBrowser("https://www.dropbox.com/oauth2/authorize?response_type=code&code_challenge_method=S256" +
                             "&client_id=" + Uri.EscapeDataString(AppKey) + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
                             "&code_challenge=" + challenge + "&state=" + state);
                code = await WaitForCodeAsync(listener, state);
            }
            catch (Exception ex) when (ex is HttpListenerException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                throw new DropboxException("Couldn't finish signing in to Dropbox. Try again.");
            }
            finally { try { listener.Close(); } catch { } }

            using var res = await _http.PostAsync("https://api.dropboxapi.com/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = AppKey,
                ["code_verifier"] = verifier, ["redirect_uri"] = RedirectUri
            }));
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw Failed(body);
            using var doc = Parse(body);
            _token = doc.RootElement.GetProperty("access_token").GetString();
            int seconds = doc.RootElement.TryGetProperty("expires_in", out var x) ? x.GetInt32() : 600;
            _expires = DateTime.UtcNow.AddSeconds(seconds - 60);
        }

        private static async Task<string> WaitForCodeAsync(HttpListener listener, string state)
        {
            var timeout = Task.Delay(TimeSpan.FromMinutes(3));
            while (true)
            {
                var next = listener.GetContextAsync();
                if (await Task.WhenAny(next, timeout) == timeout)
                    throw new DropboxException("Signing in to Dropbox took too long. Try again.");
                var context = await next;
                var query = context.Request.QueryString;
                bool ours = query["state"] == state;
                string code = ours ? query["code"] : null;

                byte[] page = Encoding.UTF8.GetBytes(code != null ? "You're signed in. You can close this tab and go back to Perchy."
                                                                  : "Perchy couldn't sign you in.");
                context.Response.ContentType = "text/plain; charset=utf-8";
                context.Response.ContentLength64 = page.Length;
                await context.Response.OutputStream.WriteAsync(page, 0, page.Length);
                context.Response.Close();

                if (code != null) return code;
                if (ours) throw new DropboxException("Dropbox sign-in was cancelled.");
                // anything else (a favicon, a stray request) is ignored
            }
        }
    }
}
