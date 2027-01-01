using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace SahaRehberi;

internal static class UpdateInstall
{
    private record Files(string Installed, Guid Session)
    {
        public string Directory => Path.Combine(Path.GetDirectoryName(Installed)!, ".saha-rehberi-update-" + Session.ToString("N"));
        public string Worker => Path.Combine(Directory, "installer.exe");
        public string Candidate => Path.Combine(Directory, "download.exe");
        public string Backup => Path.Combine(Directory, "previous.exe");
        public string ReadyEvent => @"Local\SahaRehberiReady-" + Session.ToString("N");

        public bool TryCleanUp()
        {
            try
            {
                File.Delete(Worker);
                File.Delete(Candidate);
                File.Delete(Backup);
                System.IO.Directory.Delete(Directory);
                return true;
            }
            catch (DirectoryNotFoundException) { return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    private readonly record struct ProcessId(int Id, long Started)
    {
        public static ProcessId From(Process process) => new(process.Id, process.StartTime.ToUniversalTime().Ticks);

        public static bool TryParse(string id, string started, out ProcessId identity)
        {
            identity = default;
            if (!int.TryParse(id, CultureInfo.InvariantCulture, out int number) || number <= 0
                || !long.TryParse(started, CultureInfo.InvariantCulture, out long time) || time <= 0) return false;
            identity = new ProcessId(number, time);
            return true;
        }

        public string IdArgument => Id.ToString(CultureInfo.InvariantCulture);
        public string StartedArgument => Started.ToString(CultureInfo.InvariantCulture);

        public async Task WaitForExit(TimeSpan timeout)
        {
            Process process;
            try { process = Process.GetProcessById(Id); }
            catch (ArgumentException) { return; }
            using (process)
            using (var limit = new CancellationTokenSource(timeout))
            {
                try
                {
                    if (process.HasExited || From(process) != this) return;
                    await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (InvalidOperationException) when (process.HasExited) { }
                catch (Win32Exception) when (process.HasExited) { }
            }
        }
    }

    public static async Task DownloadAndStart(AppRelease release, IProgress<int> progress, CancellationToken token)
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Çalışan rehberin dosya yolu bulunamadı.");
        if (!release.IsNewer || AppUpdates.ExecutableVersion(executable) != AppUpdates.Current)
            throw new InvalidDataException("Güncelleme için Windows EXE sürümünü aç.");
        var files = new Files(executable, Guid.NewGuid());
        Directory.CreateDirectory(files.Directory);
        try
        {
            await AppUpdates.Download(release, files.Candidate, progress, token).ConfigureAwait(false);
            await Task.Run(() => File.Copy(executable, files.Worker), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var current = Process.GetCurrentProcess();
            var parent = ProcessId.From(current);
            using var worker = Start(files.Worker, "--apply-update", executable, files.Session.ToString("N"),
                parent.IdArgument, parent.StartedArgument, release.Version.ToString(), release.Sha256);
        }
        catch
        {
            files.TryCleanUp();
            throw;
        }
    }

    public static async Task<int> Apply(string[] args)
    {
        if (args is not ["--apply-update", var installed, var session, var parentId, var parentStarted, var version, var digest]
            || !Path.IsPathFullyQualified(installed) || !Guid.TryParseExact(session, "N", out var id)
            || !ProcessId.TryParse(parentId, parentStarted, out var parent)
            || !Version.TryParse(version, out var next) || next <= AppUpdates.Current
            || digest.Length != 64 || !digest.All(Uri.IsHexDigit)) return 1;

        var files = new Files(Path.GetFullPath(installed), id);
        if (!string.Equals(Environment.ProcessPath, files.Worker, StringComparison.OrdinalIgnoreCase)) return 1;

        try { await parent.WaitForExit(TimeSpan.FromSeconds(20)); }
        catch (Exception error) when (error is OperationCanceledException or Win32Exception or InvalidOperationException)
        {
            ShowFailure("Rehber kapanmadığı için güncelleme durduruldu. Tekrar denemeden önce diğer rehber pencerelerini kapat.");
            return 1;
        }

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(files.Installed.ToUpperInvariant())));
        using var lockHandle = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\SahaRehberiInstall-" + key, out bool acquired);
        if (!acquired) return 1;

        try
        {
            if (AppUpdates.ExecutableVersion(files.Installed) != AppUpdates.Current)
                throw new InvalidDataException("Rehber dosyasının sürümü değişti. Güncellemeyi yeniden denetle.");
            using (var input = File.OpenRead(files.Candidate))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(input));
                if (!string.Equals(actual, digest, StringComparison.OrdinalIgnoreCase) || AppUpdates.ExecutableVersion(files.Candidate) != next)
                    throw new InvalidDataException("Hazırlanan EXE doğrulanamadı.");
            }

            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, files.ReadyEvent);
            File.Replace(files.Candidate, files.Installed, files.Backup);
            using var reopened = Restart(files, "success");
            await WaitForStartup(reopened, ready);
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            try
            {
                if (File.Exists(files.Backup)) File.Move(files.Backup, files.Installed, overwrite: true);
                using var reopened = Restart(files, "failure", error.Message);
            }
            catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
            {
                var recoveryPath = File.Exists(files.Backup) ? files.Backup : files.Installed;
                ShowFailure($"Güncelleme ve yeniden açma tamamlanamadı. Önceki rehber dosyası: {recoveryPath}\n\n{restoreError.Message}");
            }
            return 1;
        }
    }

    private static Process Restart(Files files, string result, string message = "")
    {
        using var current = Process.GetCurrentProcess();
        var worker = ProcessId.From(current);
        return Start(files.Installed, "--finish-update", files.Session.ToString("N"),
            worker.IdArgument, worker.StartedArgument, result, message);
    }

    private static Process Start(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new IOException("Rehber işlemi başlatılamadı.");
    }

    private static async Task WaitForStartup(Process process, EventWaitHandle ready)
    {
        var clock = Stopwatch.StartNew();
        while (!ready.WaitOne(0))
        {
            if (process.HasExited) throw new IOException("Yeni sürüm açılırken kapandı.");
            if (clock.Elapsed > TimeSpan.FromSeconds(45))
            {
                process.Kill();
                await process.WaitForExitAsync();
                throw new IOException("Yeni sürüm zamanında açılmadı.");
            }
            await Task.Delay(100);
        }
    }

    public static async Task Finish(string[] args, MainWindow window)
    {
        if (args is not ["--finish-update", var session, var helperId, var helperStarted, var result, var message]
            || !Guid.TryParseExact(session, "N", out var id) || !ProcessId.TryParse(helperId, helperStarted, out var helper)
            || Environment.ProcessPath is not string executable || result is not ("success" or "failure")) return;

        var files = new Files(executable, id);
        bool success = result == "success";
        window.ShowUpdateResult(success, message);
        if (success && EventWaitHandle.TryOpenExisting(files.ReadyEvent, out var ready))
        {
            using (ready) ready.Set();
        }
        try { await helper.WaitForExit(TimeSpan.FromSeconds(15)).ConfigureAwait(false); }
        catch (Exception error) when (error is OperationCanceledException or Win32Exception or InvalidOperationException) { return; }
        // Windows can keep the executable mapping briefly after the updater exits.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            if (files.TryCleanUp()) return;
            await Task.Delay(250).ConfigureAwait(false);
        }
    }

    private static void ShowFailure(string message)
        => MessageBox.Show(message, "Saha Rehberi güncellemesi", MessageBoxButton.OK, MessageBoxImage.Warning);
}
