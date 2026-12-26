// Lidproof for Windows: a tray icon that keeps the PC awake, even with the lid closed.
// Written for the C# compiler that ships with Windows (C# 5), so that build.cmd needs nothing installed.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Lidproof")]
[assembly: AssemblyProduct("Lidproof")]
[assembly: AssemblyCopyright("© 2026 Drayk0 · MIT")]
[assembly: AssemblyVersion("1.1.0.0")]

public static class Program {
  [STAThread]
  public static int Main(string[] args) {
    string what = args.Length > 0 ? args[0] : "";
    bool quiet = Array.IndexOf(args, "--quiet") > 0;
    if (what == "--selftest") return SelfTest.Run();
    Native.SetProcessDPIAware();
    Application.EnableVisualStyles();
    if (what == "--uninstall") return Setup.Uninstall(quiet);
    if (!Setup.IsInstalled) return Setup.Install(quiet);
    using (var mutex = new Mutex(false, @"Local\Lidproof")) {
      try { if (!mutex.WaitOne(what == "--updated" ? 15000 : 0)) return 0; }   // already running; after an update, the old copy is closing
      catch (AbandonedMutexException) { }        // the previous copy was killed: this one takes over
      var tray = new Tray();
      tray.Start();
      Application.Run();
      return 0;
    }
  }
}

static class Native {
  [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
  [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
  public const uint Continuous = 0x80000000, SystemRequired = 1;
}

public class Power {
  public int Battery;   // -1 without a battery
  public bool Plugged;
  public static Power Now() {
    var s = SystemInformation.PowerStatus;
    bool none = (s.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0 || s.BatteryLifePercent > 1;
    return new Power { Battery = none ? -1 : (int)Math.Round(s.BatteryLifePercent * 100), Plugged = none || s.PowerLineStatus != PowerLineStatus.Offline };
  }
}

public enum StopReason { None, Elapsed, Battery }

public static class Rules {
  public const int Cutoff = 20, Warning = 30;   // battery percentages: turn off, warn

  public static StopReason Check(DateTime? end, DateTime now, Power p) {
    if (!p.Plugged && p.Battery >= 0 && p.Battery < Cutoff) return StopReason.Battery;
    if (end.HasValue && now >= end.Value) return StopReason.Elapsed;
    return StopReason.None;
  }

  // Time left as h:mm, rounded up so that a fresh "1 hour" reads 1:00
  public static string Clock(DateTime end, DateTime now) {
    int m = (int)Math.Ceiling(Math.Max(0, (end - now).TotalMinutes));
    return string.Format("{0}:{1:00}", m / 60, m % 60);
  }
}

// What closing the lid does, on laptops. The previous choice is saved to a file, so it comes back even after a power cut.
public static class Lid {
  static readonly string Saved = Path.Combine(Tray.Folder, "lid-before.txt");   // "plugged battery"

  static string PowerCfg(string args, out bool ok) {
    var info = new ProcessStartInfo("powercfg.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
    using (var p = Process.Start(info)) {
      string text = p.StandardOutput.ReadToEnd();
      p.WaitForExit();
      ok = p.ExitCode == 0;
      return text;
    }
  }

  public static string Read() {   // null without a lid
    bool ok;
    string text = PowerCfg("/q SCHEME_CURRENT SUB_BUTTONS LIDACTION", out ok);
    return ok ? Parse(text) : null;
  }

  // The last two hexadecimal values are the current settings, plugged in then on battery, whatever the language of Windows
  public static string Parse(string text) {
    var m = Regex.Matches(text, @":\s*0x([0-9a-fA-F]+)\s*$", RegexOptions.Multiline);
    if (m.Count < 2) return null;
    return Convert.ToInt32(m[m.Count - 2].Groups[1].Value, 16) + " " + Convert.ToInt32(m[m.Count - 1].Groups[1].Value, 16);
  }

  // shortcut: changes the active power plan only; if the plan is switched meanwhile, handle each plan by its GUID
  static bool Write(string values) {
    var v = values.Trim().Split(' ');
    int plugged, battery;
    if (v.Length != 2 || !int.TryParse(v[0], out plugged) || !int.TryParse(v[1], out battery)) return false;
    bool a, b, c;
    PowerCfg("/setacvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION " + plugged, out a);
    PowerCfg("/setdcvalueindex SCHEME_CURRENT SUB_BUTTONS LIDACTION " + battery, out b);
    PowerCfg("/setactive SCHEME_CURRENT", out c);
    return a && b && c;
  }

  public static bool DoNothing() {
    if (!File.Exists(Saved)) {
      string before = Read();
      if (before == null) return true;
      File.WriteAllText(Saved, before);
    }
    return Write("0 0");
  }

  public static bool Restore() {
    if (!File.Exists(Saved)) return true;
    if (!Write(File.ReadAllText(Saved))) return false;
    File.Delete(Saved);
    return true;
  }
}

// The downloaded Lidproof.exe installs itself for this user, without administrator rights,
// and appears in the installed apps of Windows, where it can be uninstalled.
public static class Setup {
  public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Lidproof");
  public static readonly string Exe = Path.Combine(Folder, "Lidproof.exe");
  static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Lidproof.lnk");
  const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Lidproof";

  public static bool IsInstalled { get { return Same(Application.ExecutablePath, Exe); } }
  static bool Same(string a, string b) { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }

  public static int Install(bool quiet) {
    var here = new Version(FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion);
    if (File.Exists(Exe) && new Version(FileVersionInfo.GetVersionInfo(Exe).FileVersion) >= here) {   // opened the download again
      Process.Start(Exe);
      return 0;
    }
    if (!quiet && !SetupWindow.Ask(Tray.T("Install Lidproof", "Installer Lidproof"),
        Tray.T("Keeps your PC awake with the lid closed.\nIt opens with Windows, next to the clock.", "Garde ton PC éveillé, capot fermé.\nIl s’ouvre avec Windows, à côté de l’horloge."),
        Tray.T("Install", "Installer"))) return 1;
    try {
      CloseOthers();
      Directory.CreateDirectory(Folder);
      // Not File.Copy: it would keep the "comes from the internet" mark, and the user just agreed to run this very file
      File.WriteAllBytes(Exe, File.ReadAllBytes(Application.ExecutablePath));
      Register();
    } catch (Exception e) {
      if (!quiet) MessageBox.Show(e.Message, Tray.T("Lidproof was not installed", "Lidproof n’a pas été installé"));
      return 2;
    }
    Process.Start(Exe);
    return 0;
  }

  // Also run after an update, to show the right version in the installed apps
  public static void Register() {
    using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey)) {
      k.SetValue("DisplayName", "Lidproof");
      k.SetValue("DisplayVersion", Updates.Current);
      k.SetValue("DisplayIcon", Exe);
      k.SetValue("Publisher", "Drayk0");
      k.SetValue("URLInfoAbout", Updates.Home);
      k.SetValue("InstallLocation", Folder);
      k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
      k.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
      k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
      k.SetValue("NoModify", 1, RegistryValueKind.DWord);
      k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }
    object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    object link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut });
    link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Exe });
    link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
  }

  public static int Uninstall(bool quiet) {
    if (!quiet && !SetupWindow.Ask(Tray.T("Uninstall Lidproof?", "Désinstaller Lidproof ?"),
        Tray.T("Your PC sleeps as usual again,\nand nothing is left behind.", "Ton PC se remettra en veille comme d’habitude,\net il ne restera rien de Lidproof."),
        Tray.T("Uninstall", "Désinstaller"))) return 1;
    CloseOthers();
    if (!Lid.Restore() && !quiet) MessageBox.Show(Tray.LidWarning, "Lidproof");
    Tray.StartsWithWindows = false;
    File.Delete(Shortcut);
    Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    Registry.CurrentUser.DeleteSubKeyTree(Updates.Key, false);
    if (Directory.Exists(Tray.Folder)) Directory.Delete(Tray.Folder, true);
    if (!quiet) SetupWindow.Ask(Tray.T("Lidproof is uninstalled", "Lidproof est désinstallé"), Tray.T("Nothing is left on your PC.", "Il ne reste rien sur ton PC."), null);
    // A running program cannot delete itself: a hidden command does it two seconds after the end
    if (IsInstalled) Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + Folder + "\"") {
      UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
    return 0;
  }

  // Any other running copy, wherever it is. What it changed on the lid is restored from its file afterwards.
  static void CloseOthers() {
    int me = Process.GetCurrentProcess().Id, session = Process.GetCurrentProcess().SessionId;
    foreach (var p in Process.GetProcesses()) using (p)   // a second download is named "Lidproof (1)"
      if ((p.ProcessName == "Lidproof" || p.ProcessName.StartsWith("Lidproof (")) && p.Id != me && p.SessionId == session) { p.Kill(); p.WaitForExit(5000); }
  }
}

// The one window of Lidproof: to install, to uninstall, and for the messages that need an answer.
class SetupWindow : Form {
  // The third button is an optional link. Gives 0, 1 or 2 for the button, -1 if the window was closed.
  public static int Choose(string title, string text, params string[] buttons) {
    using (var w = new SetupWindow(title, text, buttons)) { w.ShowDialog(); return w.choice; }
  }
  public static bool Ask(string title, string text, string action) {
    return Choose(title, text, action == null ? new[] { "OK" } : new[] { action, Tray.T("Cancel", "Annuler") }) == 0;
  }

  int choice = -1;
  readonly float scale;
  int S(int n) { return (int)(n * scale); }

  SetupWindow(string title, string text, string[] buttons) {
    using (var g = CreateGraphics()) scale = g.DpiX / 96f;
    bool light = Tray.Light("AppsUseLightTheme");
    Text = "Lidproof";
    Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("Lidproof.ico"));
    AutoScaleMode = AutoScaleMode.None;
    FormBorderStyle = FormBorderStyle.FixedDialog;
    MaximizeBox = MinimizeBox = false;
    StartPosition = FormStartPosition.CenterScreen;
    TopMost = true;
    ClientSize = new Size(S(420), S(196));
    BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(32, 32, 32);
    ForeColor = light ? Color.FromArgb(26, 26, 26) : Color.FromArgb(245, 245, 245);
    Controls.Add(new PictureBox { Image = new Icon(Icon, 64, 64).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(S(24), S(26), S(56), S(56)) });
    Controls.Add(new Label { Text = title, Font = new Font("Segoe UI Semibold", 13), Bounds = new Rectangle(S(98), S(22), S(306), S(30)) });
    Controls.Add(new Label { Text = text, Font = new Font("Segoe UI", 10), Bounds = new Rectangle(S(99), S(56), S(306), S(66)) });
    int right = S(396);
    for (int i = 0; i < buttons.Length; i++) {
      var b = new Button { Text = buttons[i], Font = new Font("Segoe UI", 10), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
      b.BackColor = i == 0 ? Color.FromArgb(0, 103, 192) : light ? Color.White : Color.FromArgb(55, 55, 55);
      b.ForeColor = i == 0 ? Color.White : ForeColor;
      b.FlatAppearance.BorderColor = i == 0 ? b.BackColor : light ? Color.FromArgb(204, 204, 204) : Color.FromArgb(72, 72, 72);
      b.Width = Math.Max(S(92), TextRenderer.MeasureText(b.Text, b.Font).Width + S(28));
      b.Height = S(34);
      right -= b.Width;
      b.Location = new Point(right, S(140));
      right -= S(8);
      int n = i;
      b.Click += delegate { choice = n; Close(); };
      Controls.Add(b);
      if (i == 0) AcceptButton = b;
      if (i == buttons.Length - 1) CancelButton = b;
    }
    if (!light) { int dark = 1; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); }
  }
}

// Looks once a day for a newer release on GitHub: the app's only network access, and it can be turned off.
// A download is installed only if it was signed with the developer's key, which is not on GitHub.
public class Updates {
  public const string Home = "https://github.com/Drayk0/lidproof", Page = Home + "/releases/latest", Key = @"Software\Lidproof";
  const string Api = "https://api.github.com/repos/Drayk0/lidproof/releases/latest", Files = Home + "/releases/download/";
  const string Modulus = "2VyGk9iG0m/fqGKX0//Zboa8Pp/QuJGWquXpadXU4ABJflOy3/dCSXZwVijvQelnA8+4bjgU3ebZQC11d7ADHo4c74z3OncPcAtyOpGNHDhYFLIj1/5SJymyJ2tw31m0LKKnCKx+cU7Rj1dR5RSrKq5iMFT7LSaicJapQnwOQqkukh1XYAPT5/LrkFwRDNKC2wN0aqnIJcN9CF3j9ykVkHKMLhO4YCCUNHryMwZ6U0h7+h0XmRFm7yrdieheoI1KSMsM+wANhPiBGxuZFHO5niMI9oFO2lBH8xnlpCfZKtRmWUX9m3DMRTk7/s6N+i8qDjTwAGxP/xoTrXisxU/YWBsIDCHnzpZJClVHX1aK1dlrwWGnSMQ0kWcrhPtR2ULJF5Hu8UfEImKX2cg2OFAZ6JDu1UrQx3NY39BY1dt8hLeKp/1xbxMf9nKJjiqqOr2SvC+NsrODHmpgqPU9kx+h4KRT4ObyTbQQx4vsuf9L3n0anuJ1D4lgRuyRvdvOVMfn";
  public static readonly string Current = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

  readonly Tray tray;
  bool busy;
  public Updates(Tray tray) { this.tray = tray; }

  static string Get(string name) { return Registry.GetValue(@"HKEY_CURRENT_USER\" + Key, name, null) as string ?? ""; }
  static void Set(string name, string value) { using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(name, value); }

  // "auto", "notify" (default: nothing is installed without the user) or "never"
  public string Mode {
    get { string m = Get("updates"); return m == "auto" || m == "never" ? m : "notify"; }
    set { Set("updates", value); Tick(); }
  }

  public string Available { get { string v = Get("updateAvailable"); return IsNewer(v, Current) ? v : null; } }

  // The tag comes from the network: only a version number ("v1.2" or "1.2.3") is accepted
  public static string VersionOf(string tag) {
    var m = Regex.Match(tag, @"\Av?([0-9]{1,5}(\.[0-9]{1,5}){1,2})\z");
    return m.Success ? m.Groups[1].Value : null;
  }

  public static bool IsNewer(string tag, string current) {
    string v = VersionOf(tag);
    return v != null && Full(v) > Full(current);
  }
  static Version Full(string v) { return new Version(v.Split('.').Length < 3 ? v + ".0" : v); }   // "1.0" is "1.0.0"

  public static bool IsGenuine(byte[] file, byte[] signature) {
    using (var rsa = new RSACryptoServiceProvider()) {
      rsa.PersistKeyInCsp = false;
      rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(Modulus), Exponent = new byte[] { 1, 0, 1 } });
      return rsa.VerifyData(file, "SHA256", signature);
    }
  }

  public void Start() {
    try { File.Delete(Setup.Exe + ".old"); } catch (Exception) { }   // still closing: next time
    if (Get("updateInstalled") == Current) {
      Setup.Register();
      tray.Tell(Tray.T("Updated to version " + Current + ".", "Mis à jour en version " + Current + "."));
    }
    Set("updateInstalled", "");
    Tick();
  }

  static byte[] Download(string url) {
    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
    using (var web = new WebClient()) {
      web.Headers[HttpRequestHeader.UserAgent] = "Lidproof";   // GitHub refuses requests without one
      return web.DownloadData(url);
    }
  }

  // The network work is done on another thread, then `done` runs on the window thread with the error, if any
  void Run(Action work, Action<Exception> done) {
    if (busy) return;
    busy = true;
    var worker = new System.ComponentModel.BackgroundWorker();
    worker.DoWork += delegate { work(); };
    worker.RunWorkerCompleted += delegate(object s, System.ComponentModel.RunWorkerCompletedEventArgs e) { busy = false; done(e.Error); };
    worker.RunWorkerAsync();
  }

  static void Look() {
    var m = Regex.Match(Encoding.UTF8.GetString(Download(Api)), "\"tag_name\"\\s*:\\s*\"([^\"]*)\"");
    string v = m.Success ? VersionOf(m.Groups[1].Value) : null;
    if (v == null) throw new InvalidDataException();
    Set("updateCheckedAt", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
    Set("updateAvailable", v);
  }

  // Every hour. The check itself is made once a day; an hour later if it failed.
  public void Tick() {
    if (Mode == "never") return;
    long last;
    long.TryParse(Get("updateCheckedAt"), out last);
    if (Math.Abs(DateTime.UtcNow.Ticks - last) < TimeSpan.TicksPerDay) { Act(); return; }
    Run(Look, delegate(Exception e) { if (e == null) Act(); });
  }

  void Act() {
    string v = Available;
    if (v == null || Mode == "never") return;
    if (Mode == "auto" && tray.Active) return;   // an update restarts Lidproof: it waits until it is off
    if (Mode == "auto") Install(v, delegate { Announce(v); });
    else Announce(v);
  }

  void Announce(string v) {   // once for each version
    if (Get("updateNotified") == v) return;
    Set("updateNotified", v);
    tray.Tell(Tray.T("Version " + v + " is available.", "La version " + v + " est disponible."), OpenPage);
  }

  public void CheckNow() {
    Run(Look, delegate(Exception e) {
      if (e != null) SetupWindow.Ask(Tray.T("Could not check for updates", "Vérification impossible"),
        Tray.T("Check your connection, then try again.", "Vérifie ta connexion, puis réessaie."), null);
      else if (Available != null) Offer();
      else SetupWindow.Ask(Tray.T("Lidproof is up to date", "Lidproof est à jour"), "Version " + Current, null);
    });
  }

  public void Offer() {
    string v = Available;
    if (v == null) return;
    int choice = SetupWindow.Choose(Tray.T("Lidproof " + v + " is available", "Lidproof " + v + " est disponible"),
      Tray.T("You have version " + Current + ".\nLidproof restarts to update.", "Tu as la version " + Current + ".\nLidproof redémarre pour se mettre à jour."),
      Tray.T("Update", "Mettre à jour"), Tray.T("What’s New", "Nouveautés"), Tray.T("Later", "Plus tard"));
    if (choice == 1) OpenPage();
    if (choice != 0) return;
    Install(v, delegate {
      if (SetupWindow.Ask(Tray.T("The update was not installed", "La mise à jour n’a pas été installée"),
          Tray.T("Nothing has changed. You can download it from GitHub instead.", "Rien n’a changé. Tu peux la télécharger sur GitHub."),
          Tray.T("Open GitHub", "Ouvrir GitHub"))) OpenPage();
    });
  }

  public static void OpenPage() { Process.Start(Page); }

  void Install(string v, Action failed) {
    string fresh = Setup.Exe + ".new", old = Setup.Exe + ".old";
    Run(delegate {
      string url = Files + "v" + v + "/Lidproof.exe";
      byte[] signature = Download(url + ".sig"), file = Download(url);
      if (!IsGenuine(file, signature)) throw new InvalidDataException();
      File.WriteAllBytes(fresh, file);
      // The signature proves who made the file, not that it is the right one: an older release is signed too
      var info = FileVersionInfo.GetVersionInfo(fresh);
      if (info.ProductName != "Lidproof" || new Version(info.FileVersion) != new Version(Full(v) + ".0")) throw new InvalidDataException();
      File.Delete(old);
      File.Move(Setup.Exe, old);   // Windows lets a running program be renamed, not replaced
      try { File.Move(fresh, Setup.Exe); } catch (Exception) { File.Move(old, Setup.Exe); throw; }
      Set("updateInstalled", Full(v).ToString());
    }, delegate(Exception e) {
      if (e != null) { try { File.Delete(fresh); } catch (Exception) { } failed(); return; }
      Process.Start(Setup.Exe, "--updated");
      tray.Quit();
    });
  }
}

public class Tray {
  public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lidproof");
  const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
  const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
  static readonly bool French = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
  public static string T(string en, string fr) { return French ? fr : en; }

  public readonly ContextMenuStrip Menu = new ContextMenuStrip();
  public bool Active;
  public DateTime? End;   // null = until turned off
  readonly NotifyIcon icon = new NotifyIcon();
  readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15000 };
  readonly System.Windows.Forms.Timer hourly = new System.Windows.Forms.Timer { Interval = 3600000 };
  readonly Updates updates;
  Action onClick;   // what a click on the last message does
  bool toldUnplugged, toldLow;

  public Tray() {
    updates = new Updates(this);
    Menu.Font = new Font("Segoe UI", 10);
    bool light = Light("AppsUseLightTheme");
    Menu.Renderer = new MenuRenderer(light);
    Menu.ForeColor = light ? Color.FromArgb(26, 26, 26) : Color.FromArgb(240, 240, 240);
    Menu.Opening += delegate { Build(); };
    Menu.Opened += RoundCorners;
    Build();   // a menu that is empty when first shown gets the wrong size
  }

  public void Start() {
    bool first = !Directory.Exists(Folder);
    Directory.CreateDirectory(Folder);
    if (first || StartsWithWindows) StartsWithWindows = true;   // also corrects the path written by version 1.0
    icon.ContextMenuStrip = Menu;
    icon.MouseUp += delegate(object s, MouseEventArgs e) {      // left click opens the same menu as right click
      if (e.Button == MouseButtons.Left)
        typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(icon, null);
    };
    Refresh();
    icon.Visible = true;
    if (!Lid.Restore()) Tell(LidWarning);
    timer.Tick += delegate { Check(); };
    timer.Start();
    icon.BalloonTipClicked += delegate { if (onClick != null) onClick(); };
    hourly.Tick += delegate { updates.Tick(); };
    hourly.Start();
    SystemEvents.SessionEnding += delegate { TurnOff(); };
    if (first) Tell(T("Click this icon to keep your PC awake.", "Clique sur cette icône pour garder ton PC éveillé."));
    updates.Start();
  }

  public static string LidWarning {
    get { return T("Windows refused to restore what closing the lid does. Check it in Power Options.",
                   "Windows a refusé de rétablir l’action du capot. Vérifie-la dans les Options d’alimentation."); }
  }

  void TurnOn(int hours) {   // 0 = until turned off
    var p = Power.Now();
    if (Rules.Check(null, DateTime.Now, p) == StopReason.Battery) {
      Tell(T("Not turned on: battery at " + p.Battery + "%.", "Pas activé : batterie à " + p.Battery + " %."));
      return;
    }
    if (!Active) {
      // Tied to this process: if it stops, Windows sleeps normally again
      if (Native.SetThreadExecutionState(Native.Continuous | Native.SystemRequired) == 0) {
        Tell(T("Not turned on: Windows refused.", "Pas activé : Windows a refusé."));
        return;
      }
      if (!Lid.DoNothing()) Tell(T("Sleep is blocked, but closing the lid may still put the PC to sleep.",
                                   "La veille est bloquée, mais fermer le capot peut encore mettre le PC en veille."));
    }
    Active = true;
    End = hours > 0 ? DateTime.Now.AddHours(hours) : (DateTime?)null;
    toldUnplugged = !p.Plugged;
    toldLow = false;
    Refresh();
  }

  void TurnOff() {
    if (!Active) return;
    Native.SetThreadExecutionState(Native.Continuous);
    Active = false;
    Refresh();
    if (!Lid.Restore()) Tell(LidWarning);
  }

  void Check() {
    if (!Active) return;
    var p = Power.Now();
    var reason = Rules.Check(End, DateTime.Now, p);
    if (reason != StopReason.None) {
      TurnOff();
      Tell(reason == StopReason.Elapsed
        ? T("Time is up. Your PC can sleep again.", "Durée écoulée. Ton PC peut se remettre en veille.")
        : T("Battery at " + p.Battery + "%. Your PC can sleep again.", "Batterie à " + p.Battery + " %. Ton PC peut se remettre en veille."));
      return;
    }
    if (p.Plugged) { toldUnplugged = toldLow = false; }
    else {
      if (p.Battery < Rules.Warning && !toldLow) {
        toldLow = true;
        Tell(T("Battery at " + p.Battery + "%. Lidproof turns off below " + Rules.Cutoff + "%.",
               "Batterie à " + p.Battery + " %. Lidproof se coupe sous " + Rules.Cutoff + " %."));
      } else if (!toldUnplugged) {
        Tell(T("Unplugged. Lidproof stays on until the battery drops below " + Rules.Cutoff + "%.",
               "Débranché. Lidproof reste actif jusqu’à " + Rules.Cutoff + " % de batterie."));
      }
      toldUnplugged = true;
    }
    Refresh();
  }

  public void Quit() { TurnOff(); icon.Visible = false; Application.Exit(); }

  public void Tell(string text, Action clicked = null) { onClick = clicked; icon.ShowBalloonTip(5000, "Lidproof", text, ToolTipIcon.None); }

  string Status {
    get {
      if (!Active) return T("Off", "Désactivé");
      if (!End.HasValue) return T("On, no time limit", "Activé, sans limite");
      string left = Rules.Clock(End.Value, DateTime.Now);
      return T("On, " + left + " left", "Activé, reste " + left);
    }
  }

  void Build() {
    Menu.Items.Clear();
    Add(Status, null);
    Menu.Items.Add(new ToolStripSeparator());
    Add(T("Stay awake for 1 hour", "Rester éveillé 1 heure"), delegate { TurnOn(1); });
    Add(T("Stay awake for 4 hours", "Rester éveillé 4 heures"), delegate { TurnOn(4); });
    Add(T("Stay awake for 12 hours", "Rester éveillé 12 heures"), delegate { TurnOn(12); });
    Add(T("Stay awake until I turn it off", "Rester éveillé jusqu’à ce que je coupe"), delegate { TurnOn(0); });
    if (Active) Add(T("Turn off", "Désactiver"), delegate { TurnOff(); });
    Menu.Items.Add(new ToolStripSeparator());
    if (updates.Available != null) Add(T("Update to ", "Mettre à jour vers ") + updates.Available + "…", delegate { updates.Offer(); });
    var submenu = Add(T("Settings", "Réglages"), delegate { }).DropDown;
    submenu.Opened += RoundCorners;
    var settings = submenu.Items;
    Add(T("Start with Windows", "Lancer au démarrage"), delegate { StartsWithWindows = !StartsWithWindows; }, settings).Checked = StartsWithWindows;
    settings.Add(new ToolStripSeparator());
    Add(T("New versions", "Nouvelles versions"), null, settings);
    Add(T("Install automatically", "Installer automatiquement"), delegate { updates.Mode = "auto"; }, settings).Checked = updates.Mode == "auto";
    Add(T("Notify me", "Me prévenir"), delegate { updates.Mode = "notify"; }, settings).Checked = updates.Mode == "notify";
    Add(T("Never check", "Ne jamais vérifier"), delegate { updates.Mode = "never"; }, settings).Checked = updates.Mode == "never";
    Add(T("Check now…", "Vérifier maintenant…"), delegate { updates.CheckNow(); }, settings);
    settings.Add(new ToolStripSeparator());
    Add(T("Uninstall Lidproof…", "Désinstaller Lidproof…"), delegate { Process.Start(Setup.Exe, "--uninstall"); }, settings);
    Add(T("About Lidproof", "À propos de Lidproof"), delegate {
      if (SetupWindow.Choose("Lidproof " + Updates.Current, T("Free and open source, under the MIT license.\n© 2026 Drayk0", "Gratuit et open source, sous licence MIT.\n© 2026 Drayk0"),
          "OK", "GitHub") == 1) Process.Start(Updates.Home);
    });
    Add(T("Quit Lidproof", "Quitter Lidproof"), delegate { Quit(); });
  }

  static void RoundCorners(object menu, EventArgs e) {   // Windows 11
    int round = 2;
    Native.DwmSetWindowAttribute(((Control)menu).Handle, 33, ref round, 4);
  }

  ToolStripMenuItem Add(string text, EventHandler action, ToolStripItemCollection menu = null) {
    var i = new ToolStripMenuItem(text) { Padding = new Padding(0, 3, 0, 3), Enabled = action != null };
    if (action != null) i.Click += action;
    if (menu != null) i.ForeColor = Menu.ForeColor;
    (menu ?? Menu.Items).Add(i);
    return i;
  }

  public static bool StartsWithWindows {
    get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Lidproof") != null; }
    set {
      using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) {
        if (value) k.SetValue("Lidproof", "\"" + Setup.Exe + "\"");
        else k.DeleteValue("Lidproof", false);
      }
    }
  }

  public static bool Light(string name) { return (Registry.GetValue(ThemeKey, name, 1) as int? ?? 1) != 0; }

  void Refresh() {
    using (var bmp = Draw(SystemInformation.SmallIconSize.Width)) {
      var old = icon.Icon;
      icon.Icon = Icon.FromHandle(bmp.GetHicon());
      if (old != null) Native.DestroyIcon(old.Handle);
    }
    icon.Text = "Lidproof: " + Status;
  }

  // The Windows laptop symbol, with a green dot when Lidproof is on
  Bitmap Draw(int size) {
    var bmp = new Bitmap(size, size);
    using (var g = Graphics.FromImage(bmp))
    using (var family = Symbols())
    using (var font = new Font(family, size * 0.8f, GraphicsUnit.Pixel))
    using (var ink = new SolidBrush(Light("SystemUsesLightTheme") ? Color.Black : Color.White))
    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.TextRenderingHint = TextRenderingHint.AntiAlias;
      g.DrawString("\uE7F8", font, ink, new RectangleF(0, 0, size, size), center);
      if (Active) {
        float d = size * 0.42f, x = size - d;
        g.CompositingMode = CompositingMode.SourceCopy;   // clears a ring around the dot
        g.FillEllipse(Brushes.Transparent, x - 1.5f, x - 1.5f, d + 1.5f, d + 1.5f);
        g.CompositingMode = CompositingMode.SourceOver;
        using (var green = new SolidBrush(Color.FromArgb(52, 199, 89))) g.FillEllipse(green, x, x, d - 0.5f, d - 0.5f);
      }
    }
    return bmp;
  }

  static FontFamily Symbols() {
    try { return new FontFamily("Segoe Fluent Icons"); }        // Windows 11
    catch (ArgumentException) { return new FontFamily("Segoe MDL2 Assets"); }   // Windows 10
  }
}

class MenuRenderer : ToolStripProfessionalRenderer {
  public MenuRenderer(bool light) : base(new MenuColors(light)) { RoundedEdges = false; }
  protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {   // black by default, even on a dark menu
    e.ArrowColor = e.Item.ForeColor;
    base.OnRenderArrow(e);
  }
  // The standard check mark is a tiny black one in a blue box, hard to see on a dark menu.
  // Ours is drawn with the text, to be centered between the edge of the menu and the text.
  protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
  protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
    base.OnRenderItemText(e);
    var item = e.Item as ToolStripMenuItem;
    if (item == null || !item.Checked) return;
    int textStart = e.TextRectangle.Left + item.Font.Height / 3;   // the text is drawn a little inside its rectangle
    TextRenderer.DrawText(e.Graphics, "✓", item.Font, new Rectangle(0, 0, textStart, item.Height), item.ForeColor,
      TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
  }
}

class MenuColors : ProfessionalColorTable {
  readonly Color Back, Hover, Line;
  public MenuColors(bool light) {
    Back = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(44, 44, 44);
    Hover = light ? Color.FromArgb(234, 234, 234) : Color.FromArgb(64, 64, 64);
    Line = light ? Color.FromArgb(222, 222, 222) : Color.FromArgb(72, 72, 72);
  }
  public override Color ToolStripDropDownBackground { get { return Back; } }
  public override Color ImageMarginGradientBegin { get { return Back; } }
  public override Color ImageMarginGradientMiddle { get { return Back; } }
  public override Color ImageMarginGradientEnd { get { return Back; } }
  public override Color MenuBorder { get { return Line; } }
  public override Color MenuItemBorder { get { return Hover; } }
  public override Color MenuItemSelected { get { return Hover; } }
  public override Color SeparatorDark { get { return Line; } }
  public override Color SeparatorLight { get { return Back; } }
}

// Lidproof.exe --selftest: exit code 0 if the rules hold, 1 otherwise (used by the GitHub build)
static class SelfTest {
  static readonly byte[] Signed = Convert.FromBase64String("mKbn8ynN80NbNLaGwSd0LPYwWd3mmGU8knxvSAd6WQhhympGPFL+S1q+d49nCUW7NcdNKwYhLDMe7JJoKiUhgCyWImOVdTunvx6n5tA+leNGzgtLmPnKHEskIpU8VxIxDgipesqsgK2NONvwDFkAcbujG+Y3S/1Ptdt3MHZ//wh4HzslQJxyDDfoZUJdx1cCSV/mar90G6NSPxCAfEj8v9Aa76E29w1PLiUow1uQQHhXn5iA6SYJKPU4Jcqz/Fn1zaAZExZu+dP9A3ZP4ATbT3NzJ36NN9ZbnjJIvRlyYf3dUIILGWvXraYfCVTFGUdniuuNB6XULFM/VrP5i2qF+j+irZNDRwwal3aRjK1Lco5CNZcFfXjaBUyafRVdVv957SRq+Sll5YyxSSz2p3yIrFPPw7Q3xPdUHMxF+ia8+f+fx7MLwBZZ3Y0WARFHCwPf9YcjYUPuIhezkmiARd9L5JytRN4mY6kjoVIxGrgZNAv1X5TuUrNg+IgwsUZA9S22");   // "Lidproof", signed with the developer's key

  public static int Run() {
    var now = new DateTime(2026, 1, 1, 12, 0, 0);
    var later = now.AddHours(1);
    Func<int, bool, Power> power = delegate(int b, bool plugged) { return new Power { Battery = b, Plugged = plugged }; };
    bool ok = Rules.Check(null, now, power(80, false)) == StopReason.None
      && Rules.Check(later, now, power(20, false)) == StopReason.None
      && Rules.Check(later, now, power(19, false)) == StopReason.Battery
      && Rules.Check(later, now, power(5, true)) == StopReason.None
      && Rules.Check(null, now, power(-1, true)) == StopReason.None
      && Rules.Check(now, now, power(80, true)) == StopReason.Elapsed
      && Rules.Clock(later, now) == "1:00"
      && Rules.Clock(now.AddSeconds(61), now) == "0:02"
      && Rules.Clock(now, later) == "0:00"
      && Lid.Parse("Index: 0x00000003\r\nAC : 0x00000001\r\nDC : 0x00000002\r\n") == "1 2"
      && Lid.Parse("no lid") == null
      && Updates.IsNewer("v1.1", "1.0.9") && Updates.IsNewer("1.10", "1.9.0") && !Updates.IsNewer("v1.0", "1.0.0") && !Updates.IsNewer("0.9", "1.0.0")
      && !Updates.IsNewer("v9 <script>", "1.0.0") && !Updates.IsNewer("v9/../..", "1.0.0") && !Updates.IsNewer("", "1.0.0")
      && Updates.IsGenuine(Encoding.ASCII.GetBytes("Lidproof"), Signed) && !Updates.IsGenuine(Encoding.ASCII.GetBytes("Lidproog"), Signed)
      && !Updates.IsGenuine(Encoding.ASCII.GetBytes("Lidproof"), new byte[384]);
    return ok ? 0 : 1;
  }
}
