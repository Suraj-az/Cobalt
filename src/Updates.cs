using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Cobalt
{
    internal sealed class Release
    {
        const string Repository = "Suraj-az/Cobalt";
        internal const string Project = "https://github.com/" + Repository;
        const string NoticeUrl = "https://raw.githubusercontent.com/" + Repository + "/main/.github/cobalt-update.txt";
        const string PublicKey = "<RSAKeyValue><Modulus>zCc06UVJrcV1yADdLSZBjdTVFCIOp9cQknsUxE5Jtp/4OlzlO2xO5B0GUsZkmTrG2dNGnRacQSZfMGwSilCXomBLx3tGk4rWQ6NXlwaCpc1fMdJtl2qX+1qLlF9qCMb3jpbqe8m7NeKhPkRgAm9ioe6hLo3W8NnOxNfDXDuqDc9J9VtCRvcwxSHZnwyTZHYWw1G8ueqWuw4SFeoaEVvYd9eW1haLJUcQkZ9T6sVKMxO0P6K46oMpJMEg70BSyRua1eWRPqWCZhT1t60fGTVTyO1qH5Xi4MoIbsM7+52LbnvyyFLhoRUkRDmXI4zcqVe6q4p6EIlG+na6TJ915FL+0umMifWpde4M5jgD+mdc1jV3rtiWPZYiDHgWrqpmxm8enGlfLkkScaghWntntIgE3t4ihCC/eMc9BkBL/u/OXattrgS3+YYk9V6X6lIEOosq8dtmEa/I2K1kBq/uizYR7kY8M0aWxI3nMxmZwEokrF2SXtOgbLdSzkg7UJ1FF9tR</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        internal Version Version;
        internal long Size;
        internal string Digest;

        internal static Release Parse(string notice)
        {
            string[] lines = notice.Split('\n');
            if (lines.Length != 2) throw new InvalidDataException();
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(PublicKey);
                if (!rsa.VerifyData(Encoding.ASCII.GetBytes(lines[0]), "SHA256", Convert.FromBase64String(lines[1])))
                    throw new InvalidDataException();
            }
            Match m = Regex.Match(lines[0], @"\ACobalt ([0-9]+\.[0-9]+\.[0-9]+) ([0-9]+) ([0-9A-F]{64})\z");
            if (!m.Success) throw new InvalidDataException();
            long size = long.Parse(m.Groups[2].Value, U.Inv);
            if (size <= 0 || size > 512L * 1024 * 1024) throw new InvalidDataException();
            return new Release { Version = new Version(m.Groups[1].Value), Size = size, Digest = m.Groups[3].Value };
        }

        static async Task Fetch(string url, Stream output, long limit, CancellationToken token)
        {
            using (var client = new HttpClient())
            using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage.RequestUri.Scheme != "https" || response.Content.Headers.ContentLength > limit)
                    throw new InvalidDataException();
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (token.Register(input.Dispose))
                {
                    byte[] buffer = new byte[65536];
                    int n;
                    while ((n = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        limit -= n;
                        if (limit < 0) throw new InvalidDataException();
                        output.Write(buffer, 0, n);
                    }
                }
            }
        }

        static async Task<string> ReadNotice(string url)
        {
            using (var data = new MemoryStream())
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                await Fetch(url, data, 4096, timeout.Token).ConfigureAwait(false);
                return Encoding.ASCII.GetString(data.ToArray());
            }
        }

        internal static Task<Release> Latest()
        {
            return Lookup(ReadNotice);
        }

        internal static async Task<Release> Lookup(Func<string, Task<string>> read)
        {
            // The transition release also carries the notice for clients on 1.0.0.
            // Only retry transport failures. Never replace an invalid signed response.
            string notice;
            try { notice = await read(NoticeUrl).ConfigureAwait(false); }
            catch (HttpRequestException) { notice = null; }
            catch (OperationCanceledException) { notice = null; }

            if (notice == null)
                notice = await read(Project + "/releases/latest/download/cobalt-update.txt").ConfigureAwait(false);
            return Parse(notice);
        }

        internal bool Matches(Stream stream)
        {
            if (stream.Length != Size) return false;
            stream.Position = 0;
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "") == Digest;
        }

        internal async Task<string> Download()
        {
            string name = "CobaltSetup-" + Version + ".exe";
            string folder = Path.Combine(AppEnv.CacheDir, "updates", Version.ToString());
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, name);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15)))
                {
                    await Fetch(Project + "/releases/download/v" + Version + "/" + name, stream, Size, timeout.Token).ConfigureAwait(false);
                    if (!Matches(stream)) throw new InvalidDataException();
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
                return folder;
            }
            finally { U.TryDelete(temp); }
        }
    }

    public partial class MainUi
    {
        Release _available;
        bool _checking;

        void WireUpdates()
        {
            chkCheckUpdates.IsChecked = UI_.B("CheckUpdates");
            chkCheckUpdates.Click += (s, e) => { UI_["CheckUpdates"] = chkCheckUpdates.IsChecked == true; SaveSettings(); };
            btnCheckUpdates.Click += (s, e) => CheckForUpdates(true);
            btnGitHub.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(Release.Project) { UseShellExecute = true }); }
                catch { Toast("Could not open GitHub."); }
            };
            btnGetUpdate.Click += (s, e) => DownloadUpdate();
        }

        async void CheckForUpdates(bool manual)
        {
            if (_checking || Args.Screenshot != null || AppEnv.Mode != "installed") return;
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd", U.Inv);
            if (!manual && (!UI_.B("CheckUpdates") || UI_.S("UpdateDate") == today)) return;
            if (!manual) { UI_["UpdateDate"] = today; SaveSettings(); }
            _checking = true;
            btnCheckUpdates.IsEnabled = false;
            ShowIf(btnGetUpdate, false);
            txtUpdate.Text = "Checking GitHub…";
            try
            {
                var release = await Task.Run(() => Release.Latest());
                UI_["UpdateDate"] = today;
                SaveSettings();
                if (release.Version <= new Version(AppEnv.Version))
                {
                    txtUpdate.Text = "You’re up to date.";
                    return;
                }
                _available = release;
                txtUpdate.Text = "Cobalt " + release.Version + " is available.";
                btnGetUpdate.Content = "Download update · " + U.FormatBytes(release.Size);
                ShowIf(btnGetUpdate, true);
                if (!manual) Toast(txtUpdate.Text, 9000, "View update", () => { navSettings.IsChecked = true; navSetAbout.IsChecked = true; });
            }
            catch { txtUpdate.Text = "Couldn’t verify the latest release. Try again or open GitHub."; }
            finally { _checking = false; btnCheckUpdates.IsEnabled = true; }
        }

        async void DownloadUpdate()
        {
            if (_checking || _available == null) return;
            _checking = true;
            btnGetUpdate.IsEnabled = btnCheckUpdates.IsEnabled = false;
            txtUpdate.Text = "Downloading and verifying setup…";
            try
            {
                string folder = await Task.Run(() => _available.Download());
                txtUpdate.Text = "Verified. Exit Cobalt and run setup from the folder that opened.";
                OpenPath(folder);
            }
            catch { txtUpdate.Text = "Download or verification failed. Try again or open GitHub."; }
            finally { _checking = false; btnGetUpdate.IsEnabled = btnCheckUpdates.IsEnabled = true; }
        }
    }
}
