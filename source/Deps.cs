using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using Microsoft.Win32;

// .NET Framework 4.8, x64 Windows. No changes to an existing compatible installation.
public static class Deps
{
    // SHA-256 published with the two tagged releases, not a mutable "latest" URL.
    public const string ObsUrl = "https://github.com/obsproject/obs-studio/releases/download/33.0.3/OBS-Studio-33.0.3-Windows-x64-Installer.exe";
    public const string ObsHash = "700be33c01468c2a1e43820bbcc49ba914f570f0f82250022bb680fba43b2a67";
    public const string SwitcherUrl = "https://github.com/WarmUpTill/SceneSwitcher/releases/download/1.37.2/advanced-scene-switcher-1.37.2-windows-x64-Installer.exe";
    public const string SwitcherHash = "517b6aaa0ef5f9db0b3e6dae5ddb8c95744b15ab1d8132dfd0e4c0599390e2cd";
    const string Plugin = "advanced-scene-switcher";

    public static bool IsObsRunning()
    {
        foreach (string name in new[] { "obs64", "obs32" })
        {
            Process[] found = Process.GetProcessesByName(name);
            foreach (Process p in found) p.Dispose();
            if (found.Length > 0) return true;
        }
        return false;
    }

    static string Resolve(string raw)
    {
        if (String.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            string dir = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (!Path.IsPathRooted(dir) || dir.StartsWith(@"\\")) return null;
            string exe = Path.GetFullPath(dir.EndsWith(@"\obs64.exe", StringComparison.OrdinalIgnoreCase)
                ? dir : Path.Combine(dir, @"bin\64bit\obs64.exe"));
            return File.Exists(exe) && File.Exists(Path.Combine(Path.GetDirectoryName(exe), "obs.dll")) ? exe : null;
        }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    public static string FindObs()
    {
        // Prefer the active installation if several legitimate copies coexist.
        Process[] processes = Process.GetProcessesByName("obs64");
        try
        {
            foreach (Process p in processes)
            {
                try { string found = Resolve(p.MainModule.FileName); if (found != null) return found; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
                catch (NotSupportedException) { }
            }
        }
        finally { foreach (Process p in processes) p.Dispose(); }
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var key = root.OpenSubKey(@"SOFTWARE\OBS Studio"))
                {
                    string found = key == null ? null : Resolve(key.GetValue("") as string);
                    if (found != null) return found;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }
        foreach (string path in new[] { @"%ProgramW6432%\obs-studio", @"%ProgramFiles%\obs-studio",
            @"%LOCALAPPDATA%\Programs\obs-studio", @"%ProgramFiles(x86)%\Steam\steamapps\common\OBS Studio" })
        {
            string found = Resolve(path);
            if (found != null) return found;
        }
        return null;
    }

    static string ObsRoot(string obsPath)
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(obsPath), @"..\.."));
    }

    public static bool IsPortable(string obsPath)
    {
        if (String.IsNullOrEmpty(obsPath)) return false;
        string root = ObsRoot(obsPath);
        return File.Exists(Path.Combine(root, "portable_mode")) || File.Exists(Path.Combine(root, "portable_mode.txt"));
    }

    public static string FindSwitcher(string obsPath)
    {
        if (String.IsNullOrEmpty(obsPath) || !File.Exists(obsPath)) return null;
        string root = ObsRoot(obsPath);
        string plugins = IsPortable(obsPath) ? Path.Combine(root, "plugins") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"obs-studio\plugins");
        int major = FileVersionInfo.GetVersionInfo(obsPath).FileMajorPart;
        string dll = Plugin + ".dll";
        // OBS 33 switched to ProgramData\obs-studio\plugins\NAME\NAME.dll.
        string current = Path.Combine(plugins, Plugin, dll);
        if ((major == 0 || major >= 33) && File.Exists(current)) return current;
        if (major < 34)
        {
            foreach (string path in new[] { Path.Combine(plugins, Plugin, @"bin\64bit", dll),
                    Path.Combine(root, @"obs-plugins\64bit", dll) })
                if (File.Exists(path)) return path;
        }
        return null;
    }

    public static bool HasSwitcher(string obsPath) { return FindSwitcher(obsPath) != null; }

    static void CheckClosed()
    {
        if (IsObsRunning())
            throw new InvalidOperationException("OBS가 실행 중입니다. 방송·녹화가 끝난 뒤 OBS를 정상 종료하고 자동 설정을 다시 눌러 주세요.");
    }

    static void Download(string url, string dest, Action<string> notify)
    {
        Uri uri = new Uri(url);
        for (int redirect = 0; redirect < 6; redirect++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
                !(uri.Host == "github.com" || uri.Host == "release-assets.githubusercontent.com" ||
                  uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com"))
                throw new IOException("공식 배포 주소에서 벗어난 다운로드를 중단했습니다.");
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = "DNFRetryMonitor-Setup/1.0";
            req.AllowAutoRedirect = false;
            req.Timeout = 60000;
            req.ReadWriteTimeout = 90000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if ((int)resp.StatusCode >= 300 && (int)resp.StatusCode < 400)
                {
                    string next = resp.Headers[HttpResponseHeader.Location];
                    if (String.IsNullOrEmpty(next)) throw new IOException("배포 파일 경로가 올바르지 않습니다.");
                    uri = new Uri(uri, next); continue;
                }
                const long max = 512L * 1024 * 1024;
                if (resp.StatusCode != HttpStatusCode.OK || resp.ContentLength > max)
                    throw new IOException("설치 파일 응답을 확인할 수 없습니다.");
                using (Stream source = resp.GetResponseStream())
                using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[131072];
                    int read, last = -1;
                    long total = 0;
                    while ((read = source.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += read;
                        if (total > max) throw new IOException("설치 파일이 허용 용량을 초과합니다.");
                        output.Write(buf, 0, read);
                        int percent = (int)(total * 100 / Math.Max(1, resp.ContentLength));
                        if (resp.ContentLength > 0 && percent / 5 > last)
                        {
                            notify("공식 설치 파일 다운로드 " + percent + "%"); last = percent / 5;
                        }
                    }
                    if (total == 0 || (resp.ContentLength > 0 && total != resp.ContentLength))
                        throw new EndOfStreamException("다운로드가 끝나기 전에 연결이 종료되었습니다.");
                }
                return;
            }
        }
        throw new IOException("설치 파일 경로를 확인할 수 없습니다.");
    }

    static void Install(string label, string url, string expected, Action<string> notify)
    {
        CheckClosed();
        string dir = Path.Combine(Path.GetTempPath(), "DNFRetry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, Path.GetFileName(new Uri(url).AbsolutePath));
        try
        {
            notify(label + " 공식 설치 파일을 받는 중입니다.");
            Download(url, exe, notify);
            // Lock against replacement between hash validation and the interactive installer launch.
            using (var f = File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
                if (!String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(label + " 설치 파일의 SHA-256이 일치하지 않아 실행하지 않았습니다.");
                CheckClosed();
                notify(label + " 검증 완료. 설치를 진행하고 완료 화면에서 OBS 자동 실행은 해제해 주세요.");
                var start = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true };
                // No silent flags, no forced elevation, no killing user processes.
                using (var setup = Process.Start(start))
                {
                    if (setup == null) throw new IOException(label + " 설치 마법사를 열 수 없습니다.");
                    setup.WaitForExit();
                    if (setup.ExitCode != 0)
                        throw new InvalidOperationException(label + " 설치가 완료되지 않았습니다. 종료 코드 " + setup.ExitCode);
                }
            }
        }
        finally
        {
            try { File.Delete(exe); Directory.Delete(dir, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Call from a worker thread. Never changes a running OBS process or its configuration.
    public static void Ensure(string obsPath, Action<string> progress)
    {
        Action<string> notify = progress ?? delegate(string unused) { };
        if (!Environment.Is64BitOperatingSystem) throw new NotSupportedException("Windows x64가 필요합니다.");
        string obs = Resolve(obsPath) ?? FindObs();
        if (obs == null)
        {
            Install("OBS Studio 33.0.3", ObsUrl, ObsHash, notify);
            obs = FindObs();
            if (obs == null) throw new FileNotFoundException("OBS 설치 완료 후 자동 설정을 다시 눌러 주세요.");
        }
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(obs);
        var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        notify("기존 OBS Studio " + version + " 확인");
        if (version < new Version(31,1,1))
            throw new NotSupportedException("기존 OBS는 변경하지 않았습니다. Advanced Scene Switcher 1.37.2에는 OBS 31.1.1 이상이 필요합니다.");
        if (!HasSwitcher(obs))
        {
            if (IsPortable(obs))
                throw new NotSupportedException("휴대용 OBS에는 해당 버전용 플러그인 ZIP을 수동 설치한 뒤 다시 실행해 주세요.");
            Install("Advanced Scene Switcher 1.37.2", SwitcherUrl, SwitcherHash, notify);
            if (!HasSwitcher(obs))
                throw new FileNotFoundException("설치한 Advanced Scene Switcher를 확인할 수 없습니다. 설치 대상과 OBS 버전을 확인해 주세요.");
        }
        notify("Advanced Scene Switcher " + FileVersionInfo.GetVersionInfo(FindSwitcher(obs)).FileVersion + " 설치 확인");
    }
}
