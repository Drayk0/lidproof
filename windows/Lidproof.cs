// Lidproof for Windows: a tray icon that keeps the PC awake, even with the lid closed.
// Written for the C# compiler that ships with Windows (C# 5), so that build.cmd needs nothing installed.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Lidproof")]
[assembly: AssemblyProduct("Lidproof")]
[assembly: AssemblyCopyright("© 2026 Drayk0 · MIT")]
[assembly: AssemblyVersion("1.0.1.0")]

public static class Program {
  [STAThread]
  public static int Main(string[] args) {
    if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run();
    using (var mutex = new Mutex(false, @"Local\Lidproof")) {
      try { if (!mutex.WaitOne(0)) return 0; }   // already running
      catch (AbandonedMutexException) { }        // the previous copy was killed: this one takes over
      Native.SetProcessDPIAware();
      Application.EnableVisualStyles();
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

public class Tray {
  public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lidproof");
  const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
  const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
  static readonly bool French = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
  static string T(string en, string fr) { return French ? fr : en; }

  public readonly ContextMenuStrip Menu = new ContextMenuStrip();
  public bool Active;
  public DateTime? End;   // null = until turned off
  readonly NotifyIcon icon = new NotifyIcon();
  readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15000 };
  bool toldUnplugged, toldLow;

  public Tray() {
    Menu.Font = new Font("Segoe UI", 10);
    bool light = Light("AppsUseLightTheme");
    Menu.Renderer = new MenuRenderer(light);
    Menu.ForeColor = light ? Color.FromArgb(26, 26, 26) : Color.FromArgb(240, 240, 240);
    Menu.Opening += delegate { Build(); };
    Menu.Opened += delegate { int round = 2; Native.DwmSetWindowAttribute(Menu.Handle, 33, ref round, 4); };   // Windows 11 corners
    Build();   // a menu that is empty when first shown gets the wrong size
  }

  public void Start() {
    bool first = !Directory.Exists(Folder);
    Directory.CreateDirectory(Folder);
    if (first || StartsWithWindows) StartsWithWindows = true;   // also updates the path if the file was moved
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
    SystemEvents.SessionEnding += delegate { TurnOff(); };
    if (first) Tell(T("Click this icon to keep your PC awake.", "Clique sur cette icône pour garder ton PC éveillé."));
  }

  static string LidWarning {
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

  void Tell(string text) { icon.ShowBalloonTip(5000, "Lidproof", text, ToolTipIcon.None); }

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
    Add(T("Start with Windows", "Lancer au démarrage"), delegate { StartsWithWindows = !StartsWithWindows; }).Checked = StartsWithWindows;
    Add(T("Quit Lidproof", "Quitter Lidproof"), delegate { TurnOff(); icon.Visible = false; Application.Exit(); });
  }

  ToolStripMenuItem Add(string text, EventHandler action) {
    var i = new ToolStripMenuItem(text) { Padding = new Padding(0, 3, 0, 3), Enabled = action != null };
    if (action != null) i.Click += action;
    Menu.Items.Add(i);
    return i;
  }

  static bool StartsWithWindows {
    get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Lidproof") != null; }
    set {
      using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) {
        if (value) k.SetValue("Lidproof", "\"" + Application.ExecutablePath + "\"");
        else k.DeleteValue("Lidproof", false);
      }
    }
  }

  static bool Light(string name) { return (Registry.GetValue(ThemeKey, name, 1) as int? ?? 1) != 0; }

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
      && Lid.Parse("no lid") == null;
    return ok ? 0 : 1;
  }
}
