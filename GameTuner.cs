// Game Tuner: gaming tweaks for this laptop (Victus 15, i5-13420H: P-cores = logical 0-7, E-cores = 8-11, RTX 4050).
// Build: build.cmd  (uses the C# compiler that ships with Windows; C# 5, so no $"" strings or => members)
// Self-test: GameTuner.exe --selftest  (exit code 0 = OK)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

static class Tuner {
    const string OwExe  = @"C:\Program Files (x86)\Steam\steamapps\common\Overwatch\Overwatch.exe";
    static readonly string OwIni = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Overwatch\Settings\Settings_v0.ini");
    const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    static readonly string[][] DvrKeys = {
        new[] { @"System\GameConfigStore", "GameDVR_Enabled" },
        new[] { @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled" } };
    // One file per saved value; a missing file means the value did not exist before.
    static readonly string BackupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GameTuner\backup");
    static readonly string[] Games = { "ZenlessZoneZero", "Overwatch", "Polaris-Win64-Shipping", "deadlock" };  // Polaris = Tekken 8's game process ("TEKKEN 8.exe" is only its launcher)
    // Background apps worth closing before a match; true = ticked by default.
    public static readonly KeyValuePair<string, bool>[] Closable = {
        P("Rainmeter", true), P("Lively", true), P("Overwolf", true), P("figma_agent", true), P("Notion", true), P("ms-teams", true),
        P("EpicGamesLauncher", true), P("GalaxyClient", true), P("RazerAppEngine", false), P("Spotify", false), P("OneDrive", false) };
    // Apps kept running while gaming but pushed onto the E-cores so they don't steal P-core time from the game.
    static readonly string[] ToECores = { "Discord", "steamwebhelper", "steam", "RazerAppEngine", "msedgewebview2", "msedge", "Spotify",
                                          "NVIDIA App", "NVIDIA Overlay", "Rainmeter", "Lively", "OneDrive" };

    // Own power plan (copy of Balanced) so Balanced itself is never edited; Stock = switch back and delete it.
    const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    const string Plan     = "b7e1a3c0-6a1f-4d2e-9a77-0c5e9f6a1d01";
    const string Sub      = "54533251-82be-4824-96c1-47b60b740d00";  // processor settings
    // powercfg "Efficiency Class 1" = P-cores, the base setting = E-cores.
    static readonly Dictionary<string, string> Cpu = new Dictionary<string, string> {
        { "EppE", "36687f9e-e3a5-4dbf-b1dc-15eb381c6863" }, { "EppP", "36687f9e-e3a5-4dbf-b1dc-15eb381c6864" },
        { "Boost", "be337238-0d82-4146-a960-4f3749d470c7" }, { "ParkMinP", "0cc5b647-c1df-4637-891a-dec35c318584" },
        { "MaxMhzP", "75b0ae3f-bce0-45a7-8c89-c9611c25e101" } };

    static KeyValuePair<string, bool> P(string k, bool v) { return new KeyValuePair<string, bool>(k, v); }

    // ---------- pure logic (covered by --selftest) ----------
    public static string SetGpuPref(string v) { // "AppStatus=0;" -> "AppStatus=0;GpuPreference=2;"
        var parts = (v ?? "").Split(';').Where(s => s != "" && !s.StartsWith("GpuPreference=")).ToList();
        parts.Add("GpuPreference=2");
        return string.Join(";", parts) + ";";
    }
    public static string SetFpsCap(string ini, int fps) {
        ini = Regex.Replace(ini, "(?m)^FrameRateCap = \"\\d+\"", "FrameRateCap = \"" + fps + "\"");
        return Regex.Replace(ini, "(?m)^UseCustomFrameRates = \"\\d+\"", "UseCustomFrameRates = \"1\"");
    }
    public static long[] CoreMasks(byte[] effClassPerLp) { // returns {P, E, All}; highest efficiency class = P-cores
        byte top = effClassPerLp.Max(); long p = 0, e = 0;
        for (int i = 0; i < effClassPerLp.Length; i++) { if (effClassPerLp[i] == top) p |= 1L << i; else e |= 1L << i; }
        return new[] { p, e, p | e };
    }
    // Max FPS: favour clocks over power, keep P-cores unparked. Cool: efficient boost + clock cap (lower clocks need far less voltage).
    public static Dictionary<string, int> CpuValues(bool maxFps, int mhz) {
        return maxFps ? new Dictionary<string, int> { { "EppE", 10 }, { "EppP", 0 }, { "Boost", 2 }, { "ParkMinP", 100 }, { "MaxMhzP", 0 } }
                      : new Dictionary<string, int> { { "EppE", 40 }, { "EppP", 30 }, { "Boost", 4 }, { "ParkMinP", 100 }, { "MaxMhzP", mhz } };
    }

    static int SelfTest() {
        var fails = new List<string>();
        if (SetGpuPref("AppStatus=0;") != "AppStatus=0;GpuPreference=2;") fails.Add("GpuPref merge");
        if (SetGpuPref("GpuPreference=1;") != "GpuPreference=2;") fails.Add("GpuPref replace");
        if (SetGpuPref(null) != "GpuPreference=2;") fails.Add("GpuPref empty");
        string t = SetFpsCap("a\r\nFrameRateCap = \"600\"\r\nUseCustomFrameRates = \"0\"\r\n", 144);
        if (!t.Contains("FrameRateCap = \"144\"") || !t.Contains("UseCustomFrameRates = \"1\"")) fails.Add("FpsCap");
        var m = CoreMasks(new byte[] { 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0 });
        if (m[0] != 0xFF || m[1] != 0xF00 || m[2] != 0xFFF) fails.Add("CoreMasks hybrid");
        m = CoreMasks(new byte[] { 0, 0, 0, 0 });
        if (m[0] != 0xF || m[1] != 0) fails.Add("CoreMasks non-hybrid");
        if (CpuValues(false, 3700)["MaxMhzP"] != 3700 || CpuValues(true, 3700)["MaxMhzP"] != 0) fails.Add("CpuValues");
        var live = ReadCoreMasks();
        if (live[2] == 0) fails.Add("ReadCoreMasks");
        var apps = RunningApps();
        if (apps.Contains("csrss") || apps.Contains("TextInputHost")) fails.Add("RunningApps lists system processes");
        // Pin twice then Unpin must bring back a non-Normal original (like Discord's AboveNormal helpers), not Normal.
        var me = Process.GetCurrentProcess(); long aff0 = (long)me.ProcessorAffinity; var pins = new Dictionary<string, string>();
        me.PriorityClass = ProcessPriorityClass.AboveNormal; me.Refresh();
        Apply(me, true, live[0], ProcessPriorityClass.High, pins); me.Refresh(); Apply(me, true, live[0], ProcessPriorityClass.High, pins); me.Refresh();
        bool restored = Apply(me, false, 0, ProcessPriorityClass.Normal, pins); me.Refresh();
        if (!restored || me.PriorityClass != ProcessPriorityClass.AboveNormal || (long)me.ProcessorAffinity != aff0 || pins.Count != 0) fails.Add("Pin restore");
        if (Apply(me, false, 0, ProcessPriorityClass.Normal, pins)) fails.Add("Unpin of a never-pinned process");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "GameTuner-selftest.txt"),
            fails.Count == 0 ? string.Format("self-test OK (P 0x{0:X}, E 0x{1:X})", live[0], live[1]) : "FAILED: " + string.Join(", ", fails));
        return fails.Count;
    }

    // ---------- system ----------
    [DllImport("kernel32.dll")] static extern bool GetSystemCpuSetInformation(byte[] info, int len, out int ret, IntPtr proc, int flags);

    static long[] ReadCoreMasks() { // EfficiencyClass is byte 18 of each SYSTEM_CPU_SET_INFORMATION record
        int n; GetSystemCpuSetInformation(null, 0, out n, IntPtr.Zero, 0);
        var buf = new byte[n]; GetSystemCpuSetInformation(buf, n, out n, IntPtr.Zero, 0);
        var cls = new List<byte>();
        for (int o = 0; o < n; o += BitConverter.ToInt32(buf, o)) cls.Add(buf[o + 18]);
        return CoreMasks(cls.ToArray());
    }
    static readonly long[] Masks = ReadCoreMasks();
    public static string MaskInfo() { return string.Format("P-cores mask 0x{0:X}, E-cores mask 0x{1:X}", Masks[0], Masks[1]); }

    static object GetReg(string key, string name) { using (var k = Registry.CurrentUser.OpenSubKey(key)) return k == null ? null : k.GetValue(name); }
    static void SetReg(string key, string name, object v, RegistryValueKind kind) {
        using (var k = Registry.CurrentUser.CreateSubKey(key)) { if (v == null) k.DeleteValue(name, false); else k.SetValue(name, v, kind); }
    }
    static bool Running(string name) { return Process.GetProcessesByName(name).Length > 0; }
    static void WriteNoBom(string path, string text) { File.WriteAllText(path, text, new UTF8Encoding(false)); }  // matches the file Overwatch writes

    static void SaveBackupOnce() {
        if (Directory.Exists(BackupDir)) return;  // keep the original values, never overwrite them with tweaked ones
        Directory.CreateDirectory(BackupDir);
        var gpu = GetReg(GpuKey, OwExe); if (gpu != null) File.WriteAllText(Path.Combine(BackupDir, "gpu"), (string)gpu);
        for (int i = 0; i < DvrKeys.Length; i++) { var v = GetReg(DvrKeys[i][0], DvrKeys[i][1]); if (v != null) File.WriteAllText(Path.Combine(BackupDir, "dvr" + i), v.ToString()); }
        if (File.Exists(OwIni)) File.Copy(OwIni, Path.Combine(BackupDir, "Settings_v0.ini"));
    }

    public static string ApplyTweaks(int fps) {
        SaveBackupOnce();
        SetReg(GpuKey, OwExe, SetGpuPref((string)GetReg(GpuKey, OwExe)), RegistryValueKind.String);
        foreach (var d in DvrKeys) SetReg(d[0], d[1], 0, RegistryValueKind.DWord);
        string log = "Overwatch -> RTX 4050 (high performance GPU)\r\nXbox Game Bar background recording -> off";
        if (Running("Overwatch")) log += "\r\nOverwatch is running: close it and press Apply again to set the FPS cap.";
        else if (File.Exists(OwIni)) { WriteNoBom(OwIni, SetFpsCap(File.ReadAllText(OwIni), fps)); log += "\r\nOverwatch FPS cap -> " + fps; }
        return log;
    }

    public static string RestoreTweaks() {
        if (!Directory.Exists(BackupDir)) return "No game tweaks to undo.";
        string f = Path.Combine(BackupDir, "gpu");
        SetReg(GpuKey, OwExe, File.Exists(f) ? File.ReadAllText(f) : null, RegistryValueKind.String);
        for (int i = 0; i < DvrKeys.Length; i++) {
            f = Path.Combine(BackupDir, "dvr" + i);
            SetReg(DvrKeys[i][0], DvrKeys[i][1], File.Exists(f) ? (object)int.Parse(File.ReadAllText(f)) : null, RegistryValueKind.DWord);
        }
        f = Path.Combine(BackupDir, "Settings_v0.ini");
        if (File.Exists(f)) {
            if (Running("Overwatch")) return "Close Overwatch first, then press Undo again (its settings file is in use).";
            File.Copy(f, OwIni, true);
        }
        Directory.Delete(BackupDir, true);
        return "Game tweaks undone.";
    }

    static int PowerCfg(string args, out string output) {
        var psi = new ProcessStartInfo("powercfg.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = Process.Start(psi)) { output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode; }
    }
    static int PowerCfg(string args) { string o; return PowerCfg(args, out o); }
    static bool PlanExists() { string o; PowerCfg("/list", out o); return o.Contains(Plan); }

    public static string SetCpuProfile(Dictionary<string, int> v, string name) { // AC (plugged in) only; battery behaviour stays stock
        if (!PlanExists()) {
            PowerCfg("/duplicatescheme " + Balanced + " " + Plan);
            PowerCfg("/changename " + Plan + " \"Game Tuner\" \"Balanced copy tuned by GameTuner\"");
        }
        var sb = new StringBuilder("CPU profile '" + name + "' active (plan 'Game Tuner', plugged-in only):");
        foreach (var kv in v.OrderBy(x => x.Key)) {
            int rc = PowerCfg("/setacvalueindex " + Plan + " " + Sub + " " + Cpu[kv.Key] + " " + kv.Value);
            if (rc != 0) return "powercfg failed on " + kv.Key + " (exit " + rc + ").";
            sb.Append("\r\n  " + kv.Key + " = " + kv.Value);
        }
        PowerCfg("/setactive " + Plan);
        return sb.ToString();
    }

    public static string RestoreCpuProfile() {
        PowerCfg("/setactive " + Balanced);
        if (PlanExists()) PowerCfg("/delete " + Plan);
        return "Back on stock Balanced plan.";
    }

    // Original affinity + priority of every process we pinned, so Unpin is a true undo even after Game Tuner restarts.
    // Keyed by pid + start time, because pids get reused. One line per process: "pid:ticks affinity priority".
    static readonly string PinFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GameTuner\pinned.txt");
    static Dictionary<string, string> LoadPins() {
        var d = new Dictionary<string, string>();
        if (File.Exists(PinFile)) foreach (var l in File.ReadAllLines(PinFile)) { int i = l.IndexOf(' '); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); }
        return d;
    }
    static void SavePins(Dictionary<string, string> saved) { // drops processes that have exited
        var live = new HashSet<string>(Process.GetProcesses().Select(p => p.Id + ":"));
        Directory.CreateDirectory(Path.GetDirectoryName(PinFile));
        File.WriteAllLines(PinFile, saved.Where(kv => live.Contains(kv.Key.Substring(0, kv.Key.IndexOf(':') + 1))).Select(kv => kv.Key + " " + kv.Value));
    }
    // Pin: remember the original once (a second Pin must not record the pinned state), then set. Unpin: restore it.
    // Returns false on Unpin for a process we never pinned; it is left alone.
    static bool Apply(Process p, bool on, long mask, ProcessPriorityClass pri, Dictionary<string, string> saved) {
        string key = p.Id + ":" + p.StartTime.Ticks, orig;
        if (on) {
            if (!saved.ContainsKey(key)) saved[key] = (long)p.ProcessorAffinity + " " + (int)p.PriorityClass;
            p.ProcessorAffinity = new IntPtr(mask); p.PriorityClass = pri;
            return true;
        }
        if (!saved.TryGetValue(key, out orig)) return false;
        var v = orig.Split(' ');
        p.ProcessorAffinity = new IntPtr(long.Parse(v[0])); p.PriorityClass = (ProcessPriorityClass)int.Parse(v[1]);
        saved.Remove(key);
        return true;
    }

    // pick = an extra running app chosen in the UI (null = games only); it gets the same P-core treatment as the games.
    public static string SetPinning(bool on, string pick) {
        var saved = LoadPins();
        var log = new List<string>();
        foreach (var g in pick == null ? Games : Games.Concat(new[] { pick }).Distinct()) foreach (var p in Process.GetProcessesByName(g)) {
            try {
                bool done = Apply(p, on, Masks[0], ProcessPriorityClass.High, saved);
                log.Add(p.ProcessName + ": " + (on ? "P-cores, High priority" : done ? "back to its original cores and priority" : "not pinned by Game Tuner, left as is"));
            } catch (Exception ex) { log.Add(p.ProcessName + ": blocked (" + ex.Message + ") - protected by Windows or anti-cheat"); }
        }
        if (log.Count == 0) log.Add("No game running - start ZZZ, Overwatch, Tekken 8 or Deadlock first.");
        if (Masks[1] != 0) {
            var moved = new SortedSet<string>();
            foreach (var n in ToECores.Where(x => x != pick)) foreach (var p in Process.GetProcessesByName(n)) {
                try { if (Apply(p, on, Masks[1], ProcessPriorityClass.BelowNormal, saved)) moved.Add(p.ProcessName); }
                catch { }  // some helpers exit or deny access mid-loop; skipping them is fine
            }
            if (moved.Count > 0) log.Add("Background -> " + (on ? "E-cores, BelowNormal: " : "original cores and priority: ") + string.Join(", ", moved));
        }
        SavePins(saved);
        return string.Join("\r\n", log);
    }

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    // Cloaked windows exist but are not shown (input panel, suspended Store apps, frame hosts), so they are not apps you are running.
    static bool Shown(IntPtr h) { int cloaked; return h != IntPtr.Zero && (DwmGetWindowAttribute(h, 14, out cloaked, 4) != 0 || cloaked == 0); }

    // Applications only: processes in this session with a shown main window (what Task Manager calls Apps), minus Game Tuner itself.
    public static object[] RunningApps() {
        var self = Process.GetCurrentProcess();
        return Process.GetProcesses().Where(p => p.SessionId == self.SessionId && p.Id != self.Id && Shown(p.MainWindowHandle)).Select(p => p.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray();
    }

    public static string CloseApps(IEnumerable<string> names) {
        var closed = new List<string>();
        foreach (var n in names) {
            var ps = Process.GetProcessesByName(n);
            foreach (var p in ps) try { p.Kill(); } catch { }
            if (ps.Length > 0) closed.Add(n);
        }
        return closed.Count > 0 ? "Closed: " + string.Join(", ", closed) : "None of the ticked apps were running.";
    }

    public static string Temps() {
        var cpu = new List<string>();
        using (var s = new ManagementObjectSearcher("SELECT HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
            foreach (ManagementObject o in s.Get()) cpu.Add(string.Format("{0:N0} C", Convert.ToDouble(o["HighPrecisionTemperature"]) / 10 - 273.15));
        double baseMhz = 0, load = 0, perf = 0;
        using (var s = new ManagementObjectSearcher("SELECT MaxClockSpeed, LoadPercentage FROM Win32_Processor"))
            foreach (ManagementObject o in s.Get()) { baseMhz = Convert.ToDouble(o["MaxClockSpeed"]); load = Convert.ToDouble(o["LoadPercentage"] ?? 0); }
        using (var s = new ManagementObjectSearcher("SELECT PercentProcessorPerformance FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'"))
            foreach (ManagementObject o in s.Get()) perf = Convert.ToDouble(o["PercentProcessorPerformance"]);
        string gpu;
        try {
            var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=temperature.gpu,utilization.gpu --format=csv,noheader") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi)) { gpu = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); }
        } catch { gpu = "nvidia-smi not found"; }
        // MaxClockSpeed is the base clock; PercentProcessorPerformance is relative to it
        return string.Format("CPU: {0} at {1}% load, ~{2:N1} GHz  (ok < 90, hot 90-100)\r\nGPU: {3}  (ok < 85)",
            string.Join(", ", cpu), load, baseMhz * perf / 100000, gpu);
    }

    // ---------- UI ----------
    [STAThread]
    static int Main(string[] args) {
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
        Application.EnableVisualStyles();
        Application.Run(new TunerForm());
        return 0;
    }
}

// Look copied from the resume site (aronnya-win98/src/style.css): dark Win98 windows, bevels, pixel-font title bars.
class TunerForm : Form {
    static readonly Color Bg = Hex("#0a0a10"), Win = Hex("#14141d"), Well = Hex("#0d0d14"), Ink = Hex("#d6d6e4"),
                          Dim = Hex("#8a8aa3"), Lime = Hex("#ccff00"), Key = Hex("#1e1e2b");
    // bevel colours: outer top-left, outer bottom-right, inner top-left, inner bottom-right (the site's --out / --in)
    static readonly string[] Out = { "#4a4a63", "#000000", "#262635", "#08080d" }, In = { "#000000", "#33334a", "#08080d", "#1c1c29" };
    const int Taskbar = 698;
    readonly TextBox output;
    readonly List<KeyValuePair<Rectangle, string>> windows = new List<KeyValuePair<Rectangle, string>>();
    readonly List<Control> wells = new List<Control>();
    readonly PrivateFontCollection fonts = new PrivateFontCollection();
    readonly Font pixel;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    public TunerForm() {
        Text = "Game Tuner"; ClientSize = new Size(460, Taskbar + 36); StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; DoubleBuffered = true;
        BackColor = Bg; ForeColor = Ink; Font = new Font("Courier New", 10);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        string ttf = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "PressStart2P-Regular.ttf");
        if (File.Exists(ttf)) { fonts.AddFontFile(ttf); pixel = new Font(fonts.Families[0], 8, GraphicsUnit.Pixel); }
        else pixel = new Font("Courier New", 9, FontStyle.Bold);  // the site's own CSS fallback

        int y = AddWindow("game.cfg", 10, 102);
        AddLabel("Overwatch FPS cap:", y + 2, Ink);
        var fps = AddNumber(30, 600, 1, 144, 200, y);
        AddButton("Apply game tweaks", 22, y + 30, 206, () => Tuner.ApplyTweaks((int)fps.Value));
        AddButton("Undo game tweaks", 232, y + 30, 206, Tuner.RestoreTweaks);

        y = AddWindow("cpu_profile.pwr (plugged in)", 120, 102);
        AddLabel("Cool profile P-core cap (MHz):", y + 2, Ink);
        var mhz = AddNumber(2000, 4600, 100, 3800, 338, y);
        AddButton("Max FPS", 22, y + 30, 136, () => Tuner.SetCpuProfile(Tuner.CpuValues(true, 0), "Max FPS"));
        AddButton("Cool", 162, y + 30, 136, () => Tuner.SetCpuProfile(Tuner.CpuValues(false, (int)mhz.Value), "Cool"));
        AddButton("Stock", 302, y + 30, 136, Tuner.RestoreCpuProfile);

        y = AddWindow("pinning.exe (redo after each launch)", 230, 102);
        AddLabel("Also pin:", y + 2, Ink);
        const string none = "(games only)";
        var pick = new ComboBox { Location = new Point(124, y), Width = 312, DropDownStyle = ComboBoxStyle.DropDownList,
                                  FlatStyle = FlatStyle.Flat, BackColor = Well, ForeColor = Ink, MaxDropDownItems = 20 };
        pick.Items.Add(none); pick.SelectedIndex = 0;
        pick.DropDown += delegate {  // refill on open so the list is what is running now
            var keep = pick.SelectedItem;
            pick.Items.Clear(); pick.Items.Add(none); pick.Items.AddRange(Tuner.RunningApps());
            pick.SelectedItem = keep; if (pick.SelectedIndex < 0) pick.SelectedIndex = 0;
        };
        AddWell(pick);
        Func<string> picked = () => pick.SelectedIndex > 0 ? (string)pick.SelectedItem : null;
        AddButton("Pin to P-cores", 22, y + 30, 206, () => Tuner.SetPinning(true, picked()));
        AddButton("Unpin", 232, y + 30, 206, () => Tuner.SetPinning(false, picked()));

        y = AddWindow("close_before_playing.bat", 340, 190);
        var apps = new CheckedListBox { Location = new Point(24, y + 2), Size = new Size(412, 112), CheckOnClick = true,
                                        BorderStyle = BorderStyle.None, BackColor = Well, ForeColor = Ink };
        foreach (var kv in Tuner.Closable) apps.Items.Add(kv.Key, kv.Value);
        AddWell(apps);
        AddButton("Close ticked background apps", 22, y + 122, 416, () => Tuner.CloseApps(apps.CheckedItems.Cast<string>().ToList()));

        y = AddWindow("output.log", 540, 148);
        output = new TextBox { Location = new Point(24, y + 2), Size = new Size(412, 106), Multiline = true, ReadOnly = true,
                               ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Well, ForeColor = Ink, Text = "> ready" };
        AddWell(output);

        AddButton("Check temps", 4, Taskbar + 4, 150, Tuner.Temps, true);  // the lime "Start" key of the site's taskbar
        AddWell(new Label { Text = Tuner.MaskInfo(), Location = new Point(164, Taskbar + 8), Size = new Size(288, 22),
                            TextAlign = ContentAlignment.MiddleCenter, BackColor = Well, ForeColor = Dim, Font = new Font("Courier New", 9) });
    }

    static Color Hex(string h) { return ColorTranslator.FromHtml(h); }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int on = 1, caption = 0x5c2a3b;  // COLORREF is 0x00BBGGRR: #3b2a5c, the site's title-bar purple
        DwmSetWindowAttribute(Handle, 20, ref on, 4); DwmSetWindowAttribute(Handle, 35, ref caption, 4);  // Win11; ignored on older Windows
        foreach (var c in wells) SetWindowTheme(c.Handle, "DarkMode_Explorer", null);  // dark scrollbars
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;  // keeps the pixel font crisp
        using (var b = new SolidBrush(Win)) {
            foreach (var w in windows) g.FillRectangle(b, w.Key);
            g.FillRectangle(b, 0, Taskbar, ClientSize.Width, 36);
        }
        using (var p = new Pen(Hex("#4a4a63"))) g.DrawLine(p, 0, Taskbar, ClientSize.Width, Taskbar);
        foreach (var w in windows) {
            Bevel(g, w.Key, Out);
            var t = new Rectangle(w.Key.X + 3, w.Key.Y + 3, w.Key.Width - 6, 22);
            using (var b = new LinearGradientBrush(t, Hex("#3b2a5c"), Hex("#1a1a28"), 0f)) g.FillRectangle(b, t);
            using (var b = new SolidBrush(Ink)) g.DrawString(w.Value, pixel, b, t.X + 8, t.Y + 7);
        }
        foreach (var c in wells) Bevel(g, Rectangle.Inflate(c.Bounds, 2, 2), In);
    }

    static void Bevel(Graphics g, Rectangle r, string[] c) {
        for (int i = 0; i < 2; i++) {
            int x0 = r.Left + i, y0 = r.Top + i, x1 = r.Right - 1 - i, y1 = r.Bottom - 1 - i;
            using (var p = new Pen(Hex(c[i * 2]))) { g.DrawLine(p, x0, y0, x1, y0); g.DrawLine(p, x0, y0, x0, y1); }
            using (var p = new Pen(Hex(c[i * 2 + 1]))) { g.DrawLine(p, x0, y1, x1, y1); g.DrawLine(p, x1, y0, x1, y1); }
        }
    }

    int AddWindow(string title, int top, int height) {
        windows.Add(new KeyValuePair<Rectangle, string>(new Rectangle(10, top, 440, height), title));
        return top + 32;
    }
    void AddWell(Control c) { wells.Add(c); Controls.Add(c); }
    void AddLabel(string text, int y, Color color) {
        Controls.Add(new Label { Text = text, Location = new Point(24, y), AutoSize = true, BackColor = Win, ForeColor = color });
    }
    NumericUpDown AddNumber(int min, int max, int step, int value, int x, int y) {
        var n = new NumericUpDown { Minimum = min, Maximum = max, Increment = step, Location = new Point(x, y), Width = 90,
                                    BorderStyle = BorderStyle.None, BackColor = Well, ForeColor = Ink };
        n.Value = value;  // after Maximum, or a value above the default max (100) throws
        AddWell(n); return n;
    }
    void AddButton(string text, int x, int y, int w, Func<string> action, bool hot = false) {
        var b = new Button { Text = text, Location = new Point(x, y), Size = new Size(w, 30), FlatStyle = FlatStyle.Flat,
                             BackColor = hot ? Lime : Key, ForeColor = hot ? Hex("#111111") : Ink, Font = new Font("Courier New", 9.75f, FontStyle.Bold) };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = b.FlatAppearance.MouseDownBackColor = hot ? Hex("#b8e600") : Key;
        if (!hot) { b.MouseEnter += delegate { b.ForeColor = Lime; }; b.MouseLeave += delegate { b.ForeColor = Ink; }; }
        b.Paint += delegate(object s, PaintEventArgs e) { Bevel(e.Graphics, b.ClientRectangle, b.Capture ? In : Out); };  // Capture = held down
        b.Click += delegate {
            Cursor = Cursors.WaitCursor;
            try { output.Text = action(); }
            catch (Exception ex) { output.Text = "Error: " + ex.Message; }
            finally { Cursor = Cursors.Default; }
        };
        Controls.Add(b);
    }
}
