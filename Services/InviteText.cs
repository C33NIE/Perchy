using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace DesktopDisplayBoard.Services
{
    /// <summary>
    /// Reads a pasted invite message. The text comes from someone else, so only a team code
    /// and a link to a known drive are ever taken from it.
    /// </summary>
    public static class InviteText
    {
        private static readonly Regex Code = new Regex(@"enter:\s*([A-Za-z0-9]{4}-[A-Za-z0-9]{4})\b", RegexOptions.IgnoreCase);
        private static readonly Regex Url = new Regex(@"https://[^\s<>""]+", RegexOptions.IgnoreCase);

        /// <summary>The team code if this is a whole Perchy invite, otherwise null.</summary>
        public static string FindCode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 4000 || text.IndexOf("Perchy", StringComparison.OrdinalIgnoreCase) < 0) return null;
            var m = Code.Match(text);
            return m.Success ? TeamService.FormatCode(TeamService.NormalizeCode(m.Groups[1].Value)) : null;
        }

        /// <summary>The first OneDrive, SharePoint, Google Drive or Dropbox link, or null.</summary>
        public static string FindShareLink(string text)
            => string.IsNullOrEmpty(text) ? null : Url.Matches(text).Cast<Match>()
                .Select(m => m.Value.TrimEnd('.', ',', ')', ']'))
                .FirstOrDefault(IsDriveLink);

        /// <summary>The Dropbox shared folder id in an invite, or null.</summary>
        public static string FindDropboxFolder(string text)
        {
            var m = Regex.Match(text ?? "", @"Dropbox folder:\s*([0-9A-Za-z_\-]{4,64})\b");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static bool IsDriveLink(string link)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "drive.google.com" || host == "onedrive.live.com" || host == "1drv.ms"
                || host == "dropbox.com" || host == "www.dropbox.com" || host.EndsWith(".sharepoint.com");
        }
    }
}
