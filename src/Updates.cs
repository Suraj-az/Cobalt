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
    internal static class Web
    {
        // csc.exe builds declare no framework version, so .NET would offer only TLS 1.0, which GitHub refuses.
        static Web() { System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12; }

        // Reads one https file. A connection that sends nothing for half a minute counts as lost.
        internal static async Task Fetch(string url, Stream output, long limit, CancellationToken token, Action<long> progress = null)
        {
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            {
                const int patience = 30000;
                stall.CancelAfter(patience);
                try
                {
                    using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        if (response.RequestMessage.RequestUri.Scheme != "https" || response.Content.Headers.ContentLength > limit)
                            throw new InvalidDataException();
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (stall.Token.Register(input.Dispose))
                        {
                            byte[] buffer = new byte[65536];
                            long done = 0;
                            int n;
                            while ((n = await input.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(false)) > 0)
                            {
                                stall.CancelAfter(patience);
                                if ((done += n) > limit) throw new InvalidDataException();
                                output.Write(buffer, 0, n);
                                if (progress != null) progress(done);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // closing the stream to stop it shows up as other errors too
                    if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                    if (stall.IsCancellationRequested) throw new TimeoutException("The connection stopped responding.", ex);
                    throw;
                }
            }
        }

        internal static string Explain(Exception ex)
        {
            if (ex is TimeoutException) return "The connection stopped responding.";
            if (ex is HttpRequestException && ex.InnerException is System.Net.WebException) return "Check your internet connection.";
            if (ex is HttpRequestException) return "GitHub didn’t answer as expected.";
            if (ex is InvalidDataException) return "The file didn’t pass Cobalt’s checks.";
            if (ex is IOException || ex is UnauthorizedAccessException) return ex.Message;
            return "Check your internet connection.";
        }
    }

    internal sealed class Release
    {
        const string Repository = "Suraj-az/Cobalt";
        internal const string Project = "https://github.com/" + Repository;
        const string NoticeUrl = "https://raw.githubusercontent.com/" + Repository + "/main/.github/cobalt-update.txt";
        const string PublicKey = "<RSAKeyValue><Modulus>zCc06UVJrcV1yADdLSZBjdTVFCIOp9cQknsUxE5Jtp/4OlzlO2xO5B0GUsZkmTrG2dNGnRacQSZfMGwSilCXomBLx3tGk4rWQ6NXlwaCpc1fMdJtl2qX+1qLlF9qCMb3jpbqe8m7NeKhPkRgAm9ioe6hLo3W8NnOxNfDXDuqDc9J9VtCRvcwxSHZnwyTZHYWw1G8ueqWuw4SFeoaEVvYd9eW1haLJUcQkZ9T6sVKMxO0P6K46oMpJMEg70BSyRua1eWRPqWCZhT1t60fGTVTyO1qH5Xi4MoIbsM7+52LbnvyyFLhoRUkRDmXI4zcqVe6q4p6EIlG+na6TJ915FL+0umMifWpde4M5jgD+mdc1jV3rtiWPZYiDHgWrqpmxm8enGlfLkkScaghWntntIgE3t4ihCC/eMc9BkBL/u/OXattrgS3+YYk9V6X6lIEOosq8dtmEa/I2K1kBq/uizYR7kY8M0aWxI3nMxmZwEokrF2SXtOgbLdSzkg7UJ1FF9tR</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        internal Version Version;
        internal long Size;
        internal string Digest, Notice;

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
            return new Release { Version = new Version(m.Groups[1].Value), Size = size, Digest = m.Groups[3].Value, Notice = notice };
        }

        static async Task<string> ReadNotice(string url)
        {
            using (var data = new MemoryStream())
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                await Web.Fetch(url, data, 4096, timeout.Token).ConfigureAwait(false);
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
            catch (TimeoutException) { notice = null; }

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

        internal string SetupFile
        {
            get { return Path.Combine(AppEnv.CacheDir, "updates", Version.ToString(), "CobaltSetup-" + Version + ".exe"); }
        }

        internal bool Downloaded()
        {
            try { using (var stream = File.OpenRead(SetupFile)) return Matches(stream); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal async Task Download(CancellationToken token, Action<long> progress)
        {
            string file = SetupFile;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    await Web.Fetch(Project + "/releases/download/v" + Version + "/" + Path.GetFileName(file), stream, Size, token, progress).ConfigureAwait(false);
                    if (!Matches(stream)) throw new InvalidDataException();
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { U.TryDelete(temp); }
        }

        // Installers of versions that are already in use are not needed any more.
        internal static void TidyDownloads(Version upTo)
        {
            string root = Path.Combine(AppEnv.CacheDir, "updates");
            if (!PreviewStorage.Plain(root) || !Directory.Exists(root)) return;
            try
            {
                foreach (string folder in Directory.GetDirectories(root))
                {
                    Version v;
                    if (!Version.TryParse(Path.GetFileName(folder), out v) || v > upTo) continue;
                    Installer.RemoveMatching(folder, @"^CobaltSetup-\d+\.\d+\.\d+\.exe(\.[0-9a-f]{32}\.part)?$");
                }
                PreviewStorage.Empty(root);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
