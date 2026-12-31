// WinQuickPanel: quick controls for Windows laptops, with extras for Samsung ones.
// Samsung features are driven by clicking in Samsung Settings itself (UI Automation).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Radios;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Control;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using Dic = System.Collections.Generic.Dictionary<string, object>;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("WinQuickPanel")]
[assembly: AssemblyProduct("WinQuickPanel")]
[assembly: AssemblyVersion("1.0.25.0")]
[assembly: AssemblyFileVersion("1.0.25.0")]

/* Portuguese when Windows is in Portuguese, English everywhere else (--lang en or --lang pt forces one) */
static class Idioma
{
    public static readonly bool PT = Escolher();
    static bool Escolher()
    {
        var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "--lang");
        return (i > 0 && i + 1 < a.Length ? a[i + 1] : System.Globalization.CultureInfo.CurrentUICulture.Name).StartsWith("pt", StringComparison.OrdinalIgnoreCase);
    }
    public static string T(string pt, string en) { return PT ? pt : en; }
}

static class Nativo
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string classe, string titulo);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(int de, int para, bool ligar);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    public static void PegarFoco(IntPtr h)
    {
        if (GetForegroundWindow() == h) return;
        int outra = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero), minha = GetCurrentThreadId();
        AttachThreadInput(minha, outra, true); SetForegroundWindow(h); AttachThreadInput(minha, outra, false);
    }
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    /* power */
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid s, ref Guid sub, ref Guid set, out uint v);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid s, ref Guid sub, ref Guid set, out uint v);

    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint estado);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint dado, UIntPtr extra);
    public static int LerMinutos(string subgrupo, string ajuste, bool tomada)
    {
        IntPtr p; PowerGetActiveScheme(IntPtr.Zero, out p);
        Guid s = (Guid)Marshal.PtrToStructure(p, typeof(Guid)); Marshal.FreeHGlobal(p);
        Guid sub = new Guid(subgrupo), set = new Guid(ajuste); uint v;
        if (tomada) PowerReadACValueIndex(IntPtr.Zero, ref s, ref sub, ref set, out v);
        else PowerReadDCValueIndex(IntPtr.Zero, ref s, ref sub, ref set, out v);
        return (int)(v / 60);
    }

    /* display */
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dn;
        public short spec, drv, size, extra; public int fields, x, y, orient, fixedOut;
        public short color, duplex, yres, tt, collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
        public short logpix; public int bpp, w, h, flags, hz, icm, icmi, media, dither, r1, r2, pw, ph;
    }
    [DllImport("user32.dll", CharSet = CharSet.Ansi)] static extern bool EnumDisplaySettings(string d, int n, ref DEVMODE m);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)] static extern int ChangeDisplaySettingsEx(string d, ref DEVMODE m, IntPtr janela, int flags, IntPtr extra);

    // the screen whose refresh rate the panel controls: with several, the laptop's own or, on a desktop, the main one.
    // null = a laptop using only external monitors, which are left alone
    static string TelaHz()
    {
        if (SystemInformation.MonitorCount > 1)
        {
            string interna = Telas.Interna();
            if (interna != null || Painel.TemBateria) return interna;
        }
        var p = Screen.PrimaryScreen; return p == null ? null : p.DeviceName;
    }
    static DEVMODE Atual(string tela)
    {
        DEVMODE m = new DEVMODE(); m.size = (short)Marshal.SizeOf(typeof(DEVMODE));
        EnumDisplaySettings(tela, -1, ref m); return m;
    }
    public static int Hz() { return Atual(TelaHz()).hz; }
    public static List<int> HzPossiveis()
    {
        string tela = TelaHz(); DEVMODE a = Atual(tela), m = a; var s = new SortedDictionary<int, int>();
        for (int i = 0; EnumDisplaySettings(tela, i, ref m); i++) if (m.w == a.w && m.h == a.h) s[m.hz] = 0;
        return new List<int>(s.Keys);
    }
    public static string MudarHz(int hz, bool soTestar)
    {
        string tela = TelaHz(); if (tela == null) return "ignored: only external monitors";
        DEVMODE m = Atual(tela);
        if (m.hz == hz && !soTestar) return "already set";
        m.hz = hz; m.fields = 0x400000;
        int r = ChangeDisplaySettingsEx(tela, ref m, IntPtr.Zero, soTestar ? 2 : 1, IntPtr.Zero);
        return (r == 0 ? "ok" : "error " + r) + " on " + tela;
    }
}

/* volume (Core Audio) */
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    int f0(); int f1(); int f2(); int f3();
    int SetMasterVolumeLevelScalar(float v, Guid ctx);
    int f5();
    int GetMasterVolumeLevelScalar(out float v);
    int f7(); int f8(); int f9(); int f10();
    int SetMute(int mudo, Guid ctx);
    int GetMute(out int mudo);
}
[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice { int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator { int f0(); int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

static class Som
{
    static IAudioEndpointVolume Pegar() { return (IAudioEndpointVolume)Ativar(typeof(IAudioEndpointVolume).GUID); }
    public static object Ativar(Guid iid)
    {
        var e = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice d; Marshal.ThrowExceptionForHR(e.GetDefaultAudioEndpoint(0, 1, out d));
        object o;
        Marshal.ThrowExceptionForHR(d.Activate(ref iid, 23, IntPtr.Zero, out o));
        return o;
    }
    public static int Ler() { try { float v; Pegar().GetMasterVolumeLevelScalar(out v); return (int)Math.Round(v * 100); } catch { return -1; } }
    public static bool Mudo() { try { int m; Pegar().GetMute(out m); return m != 0; } catch { return false; } }
    public static void AlternarMudo() { try { Pegar().SetMute(Mudo() ? 0 : 1, Guid.Empty); } catch (Exception e) { Log.Escrever("mute: " + e.Message); } }
    // short, soft "tock" generated right here: a low tone that fades quickly
    static System.Media.SoundPlayer toque;
    static void Tocar()
    {
        if (toque == null)
        {
            const int TAXA = 44100, N = TAXA * 14 / 100;
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + N * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(TAXA); w.Write(TAXA * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(N * 2);
            double fase = 0;
            for (int i = 0; i < N; i++)
            {
                double s = i / (double)TAXA;
                fase += 2 * Math.PI * (520 + 260 * Math.Exp(-s * 70)) / TAXA; // starts slightly higher and settles
                double forca = Math.Min(1, s / 0.003) * Math.Exp(-s * 38) * Math.Min(1, (N - i) / 400.0); // no click at the start or the end
                w.Write((short)(Math.Sin(fase) * forca * 0.4 * short.MaxValue));
            }
            m.Position = 0; toque = new System.Media.SoundPlayer(m); toque.Load();
        }
        toque.Play();
    }
    // changing the volume unmutes and plays the sound at the new level
    public static void MudarComSom(int v)
    {
        Mudar(v);
        if (Mudo()) AlternarMudo();
        try { Tocar(); } catch (Exception e) { Log.Escrever("tock: " + e.Message); }
    }
    public static void Mudar(int v) { try { Pegar().SetMasterVolumeLevelScalar(v / 100f, Guid.Empty); } catch (Exception e) { Log.Escrever("volume: " + e.Message); } }
}

/* per-app volume: the same audio sessions as the Windows mixer */
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    [PreserveSig] int f0(); [PreserveSig] int f1();
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
}
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int n);
    [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s);
}
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int estado);
    [PreserveSig] int f1(); [PreserveSig] int f2(); [PreserveSig] int f3(); [PreserveSig] int f4(); [PreserveSig] int f5(); [PreserveSig] int f6(); [PreserveSig] int f7(); [PreserveSig] int f8();
    [PreserveSig] int f9(); [PreserveSig] int f10();
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
}
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float v, ref Guid ctx);
    [PreserveSig] int GetMasterVolume(out float v);
    [PreserveSig] int SetMute(int mudo, ref Guid ctx);
    [PreserveSig] int GetMute(out int mudo);
}

static class Misturador
{
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int acesso, bool herda, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    const string SISTEMA = "sistema";
    static readonly Dictionary<string, string[]> fichas = new Dictionary<string, string[]>(); // path -> name and icon

    static string Caminho(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return "";
        try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : ""; }
        finally { CloseHandle(h); }
    }

    static string[] Ficha(string caminho)
    {
        lock (fichas)
        {
            string[] f; if (fichas.TryGetValue(caminho, out f)) return f;
            string nome = "", desenho = "";
            try { nome = (FileVersionInfo.GetVersionInfo(caminho).FileDescription ?? "").Trim(); } catch (Exception e) { Log.Escrever("mixer: " + e.Message); }
            if (nome == "") nome = Path.GetFileNameWithoutExtension(caminho);
            try
            {
                using (var i = Icon.ExtractAssociatedIcon(caminho)) using (var b = i.ToBitmap()) using (var m = new MemoryStream())
                { b.Save(m, System.Drawing.Imaging.ImageFormat.Png); desenho = Convert.ToBase64String(m.ToArray()); }
            }
            catch (Exception e) { Log.Escrever("mixer: " + e.Message); }
            return fichas[caminho] = new[] { nome, desenho };
        }
    }

    // one program can own several sessions (browsers, for example): they all move together
    static void Percorrer(Action<string, int, ISimpleAudioVolume> fazer)
    {
        var g = (IAudioSessionManager2)Som.Ativar(typeof(IAudioSessionManager2).GUID);
        IAudioSessionEnumerator lista; Marshal.ThrowExceptionForHR(g.GetSessionEnumerator(out lista));
        int n; Marshal.ThrowExceptionForHR(lista.GetCount(out n));
        for (int i = 0; i < n; i++)
        {
            object s; if (lista.GetSession(i, out s) != 0) continue;
            var c = (IAudioSessionControl2)s; int estado; uint pid;
            if (c.GetState(out estado) != 0 || estado == 2) continue; // 2 = expired
            bool sistema = c.IsSystemSoundsSession() == 0;
            c.GetProcessId(out pid);
            string chave = sistema ? SISTEMA : Caminho(pid);
            if (chave != "") fazer(chave, estado, (ISimpleAudioVolume)s);
        }
    }

    public static List<Dic> Ler()
    {
        var r = new Dictionary<string, Dic>();
        Percorrer((chave, estado, v) =>
        {
            float f; int m; v.GetMasterVolume(out f); v.GetMute(out m);
            Dic d;
            if (!r.TryGetValue(chave, out d))
            {
                var ficha = chave == SISTEMA ? new[] { Idioma.T("Sons do sistema", "System sounds"), "" } : Ficha(chave);
                r[chave] = d = new Dic { { "id", chave }, { "nome", ficha[0] }, { "icone", ficha[1] }, { "vol", (int)Math.Round(f * 100) }, { "mudo", m != 0 }, { "tocando", false } };
            }
            if (estado == 1) d["tocando"] = true;
        });
        var l = new List<Dic>(r.Values);
        // fixed order so the sliders don't jump around: system sounds first, then by name
        l.Sort((a, b) => ((string)a["id"] == SISTEMA) != ((string)b["id"] == SISTEMA) ? ((string)a["id"] == SISTEMA ? -1 : 1) : string.Compare((string)a["nome"], (string)b["nome"], StringComparison.CurrentCultureIgnoreCase));
        return l;
    }

    // changing the volume also unmutes the program
    public static void Mudar(string id, int vol)
    {
        Guid ctx = Guid.Empty;
        Percorrer((chave, estado, v) => { if (chave == id) { v.SetMasterVolume(Math.Max(0, Math.Min(100, vol)) / 100f, ref ctx); v.SetMute(0, ref ctx); } });
    }
    public static void AlternarMudo(string id)
    {
        Guid ctx = Guid.Empty; int novo = -1;
        Percorrer((chave, estado, v) =>
        {
            if (chave != id) return;
            if (novo < 0) { int m; v.GetMute(out m); novo = m == 0 ? 1 : 0; }
            v.SetMute(novo, ref ctx);
        });
    }
}

static class Brilho
{
    public static int Ler()
    {
        try
        {
            using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch (Exception e) { Log.Escrever("brightness: " + e.Message); }
        return -1;
    }
    public static void Mudar(int v)
    {
        try
        {
            using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods"))
                foreach (ManagementObject o in s.Get()) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
        }
        catch (Exception e) { Log.Escrever("brightness: " + e.Message); }
    }
}

/* brightness of every screen: the laptop panel through WMI, external monitors through DDC/CI, and, with HDR on,
   the brightness of SDR content (the Windows slider in Settings > Display > HDR). DDC is slow, so everything runs on one thread */
static class Telas
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint baixo; public int alto; }
    [StructLayout(LayoutKind.Sequential)] struct Caminho { public Luid fonteAd; public uint fonteId, fonteModo, fonteFlags; public Luid alvoAd; public uint alvoId, alvoModo, tecnologia, rotacao, escala, hzNum, hzDen, varredura; public int disponivel; public uint alvoFlags, flags; }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct Modo { public uint tipo, id; public Luid ad; }
    [StructLayout(LayoutKind.Sequential)] struct Cab { public int tipo, tamanho; public Luid ad; public uint id; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct NomeFonte { public Cab cab; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string gdi; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct NomeAlvo { public Cab cab; public uint flags, tecnologia; public ushort fabricante, produto; public uint conector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string nome; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string caminho; }
    [StructLayout(LayoutKind.Sequential)] struct Cor { public Cab cab; public uint valor, codificacao, bits; }
    [StructLayout(LayoutKind.Sequential)] struct Branco { public Cab cab; public uint nivel; }
    [StructLayout(LayoutKind.Sequential)] struct MudarBranco { public Cab cab; public uint nivel; public byte final; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Fisico { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string descricao; }
    [StructLayout(LayoutKind.Sequential)] struct Pt { public int x, y; }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint caminhos, out uint modos);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint nc, [Out] Caminho[] c, ref uint nm, [Out] Modo[] m, IntPtr topologia);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref NomeFonte d);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref NomeAlvo d);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Cor d);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Branco d);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref MudarBranco d);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p, uint flags);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m, out uint n);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m, uint n, [Out] Fisico[] f);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, Fisico[] f);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint atual, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint v);

    class Tela { public string id, gdi; public int indice; public string nome; public bool interna; public int brilho = -1, sdr = -1; public Luid ad; public uint alvo; public Fisico[] fisicos; public uint min, max = 100; }
    static List<Tela> telas = new List<Tela>();
    static readonly object trava = new object();
    static readonly Dictionary<string, int> pedidos = new Dictionary<string, int>(); // "id|ddc" or "id|sdr" -> value still to apply
    static readonly AutoResetEvent acordar = new AutoResetEvent(false);
    static volatile bool lerPedido; static DateTime mudouEm = DateTime.MinValue;
    static Action mudou;

    // value of the SDR slider (0-100, like Windows) <-> SDR white level (1000 = 80 nits, 0-100 = 80-480 nits)
    static int Pct(uint nivel) { return Math.Max(0, Math.Min(100, (int)Math.Round(((int)nivel - 1000) / 50.0))); }

    public static void Iniciar(Action aoMudar)
    {
        mudou = aoMudar; lerPedido = true; acordar.Set();
        SystemEvents.DisplaySettingsChanged += (s, e) => Ler();
        var t = new Thread(Rodar); t.IsBackground = true; t.Start();
    }
    public static void Ler() { lerPedido = true; acordar.Set(); }

    public static List<Dic> Estado()
    {
        var r = new List<Dic>();
        lock (trava) foreach (var t in telas) if (t.brilho >= 0 || t.sdr >= 0) r.Add(new Dic { { "id", t.id }, { "nome", t.nome }, { "brilho", t.brilho }, { "sdr", t.sdr } });
        // --duas-telas adds a made-up OLED monitor, for pictures and tests of the layout
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--duas-telas") > 0) r.Add(new Dic { { "id", "demo2" }, { "nome", "LG OLED" }, { "brilho", 70 }, { "sdr", 45 } });
        return r;
    }

    // qual: "ddc" (the monitor's own brightness), "sdr" or "ambos" (both, the main slider)
    public static void Mudar(string id, string qual, int v)
    {
        v = Math.Max(0, Math.Min(100, v));
        lock (trava)
        {
            var t = telas.Find(x => x.id == id); if (t == null) return;
            if (qual != "sdr" && t.brilho >= 0) { t.brilho = v; pedidos[id + "|ddc"] = v; }
            if (qual != "ddc" && t.sdr >= 0) { t.sdr = v; pedidos[id + "|sdr"] = v; }
            mudouEm = DateTime.Now;
        }
        acordar.Set();
    }

    static void Rodar()
    {
        while (true)
        {
            acordar.WaitOne(5000);
            try
            {
                Aplicar();
                // a reading right after a change could bring back the old value from a slow monitor
                if (lerPedido && (DateTime.Now - mudouEm).TotalSeconds > 2) { lerPedido = false; LerTudo(); }
                else if (lerPedido) acordar.Set();
            }
            catch (Exception e) { Log.Escrever("screens: " + e.Message); }
            if (lerPedido) Thread.Sleep(300);
        }
    }

    static void Aplicar()
    {
        while (true)
        {
            string chave; int v; Tela t;
            lock (trava)
            {
                if (pedidos.Count == 0) return;
                chave = null; foreach (var k in pedidos.Keys) { chave = k; break; }
                v = pedidos[chave]; pedidos.Remove(chave);
                string id = chave.Substring(0, chave.LastIndexOf('|'));
                t = telas.Find(x => x.id == id);
            }
            if (t == null) continue;
            if (chave.EndsWith("|sdr"))
            {
                var m = new MudarBranco(); m.cab.tipo = unchecked((int)0xFFFFFFEE); m.cab.tamanho = Marshal.SizeOf(typeof(MudarBranco)); m.cab.ad = t.ad; m.cab.id = t.alvo;
                m.nivel = (uint)(1000 + v * 50); m.final = 1;
                int r = DisplayConfigSetDeviceInfo(ref m); if (r != 0) Log.Escrever("screens: SDR brightness of " + t.nome + " refused (" + r + ")");
            }
            else if (t.interna) Brilho.Mudar(v);
            else if (t.fisicos != null)
                if (!SetMonitorBrightness(t.fisicos[t.indice].h, (uint)Math.Round(t.min + (t.max - t.min) * v / 100.0))) Log.Escrever("screens: " + t.nome + " did not take the brightness");
        }
    }

    static int Listar(out Caminho[] caminhos) // the screens in use; returns the Windows error
    {
        uint nc, nm;
        int erro = GetDisplayConfigBufferSizes(2, out nc, out nm); // QDC_ONLY_ACTIVE_PATHS
        caminhos = new Caminho[nc]; var modos = new Modo[nm];
        if (erro == 0) erro = QueryDisplayConfig(2, ref nc, caminhos, ref nm, modos, IntPtr.Zero);
        if (erro == 0) Array.Resize(ref caminhos, (int)nc);
        return erro;
    }
    static string Gdi(Caminho c) // \\.\DISPLAYn
    {
        var fonte = new NomeFonte(); fonte.cab.tipo = 1; fonte.cab.tamanho = Marshal.SizeOf(typeof(NomeFonte)); fonte.cab.ad = c.fonteAd; fonte.cab.id = c.fonteId;
        return DisplayConfigGetDeviceInfo(ref fonte) == 0 ? fonte.gdi : null;
    }
    static bool EhInterna(Caminho c) { return c.tecnologia == 0x80000000 || c.tecnologia == 11 || c.tecnologia == 13; } // internal, embedded DisplayPort, embedded UDI
    // the laptop's own screen, or null when it is off or there is none
    public static string Interna()
    {
        Caminho[] caminhos; if (Listar(out caminhos) != 0) return null;
        foreach (var c in caminhos) if (EhInterna(c)) return Gdi(c);
        return null;
    }

    static void LerTudo()
    {
        var novas = new List<Tela>();
        Caminho[] caminhos; int erro = Listar(out caminhos);
        if (erro != 0) { Log.Escrever("screens: could not list them (" + erro + ")"); return; }
        foreach (var c in caminhos)
        {
            string gdi = Gdi(c); if (gdi == null) continue;
            var alvo = new NomeAlvo(); alvo.cab.tipo = 2; alvo.cab.tamanho = Marshal.SizeOf(typeof(NomeAlvo)); alvo.cab.ad = c.alvoAd; alvo.cab.id = c.alvoId;
            DisplayConfigGetDeviceInfo(ref alvo);
            // a duplicated screen shares the source (same \\.\DISPLAYn) with another: the target tells them apart
            int indice = novas.FindAll(x => x.gdi == gdi).Count;
            var t = new Tela { id = gdi + "#" + c.alvoId, gdi = gdi, indice = indice, ad = c.alvoAd, alvo = c.alvoId };
            t.interna = EhInterna(c);
            t.nome = t.interna ? Idioma.T("Tela do notebook", "Laptop screen") : string.IsNullOrEmpty(alvo.nome) ? Idioma.T("Tela", "Screen") + " " + (novas.Count + 1) : alvo.nome;
            // HDR on: the SDR content brightness
            var cor = new Cor(); cor.cab.tipo = 9; cor.cab.tamanho = Marshal.SizeOf(typeof(Cor)); cor.cab.ad = c.alvoAd; cor.cab.id = c.alvoId;
            if (DisplayConfigGetDeviceInfo(ref cor) == 0 && (cor.valor & 2) != 0)
            {
                var b = new Branco(); b.cab.tipo = 11; b.cab.tamanho = Marshal.SizeOf(typeof(Branco)); b.cab.ad = c.alvoAd; b.cab.id = c.alvoId;
                if (DisplayConfigGetDeviceInfo(ref b) == 0) t.sdr = Pct(b.nivel);
            }
            if (t.interna) t.brilho = Brilho.Ler();
            else LerDdc(t);
            novas.Add(t);
        }
        // the main screen first, the others from left to right
        var ordem = new Dictionary<string, int>();
        foreach (var s in Screen.AllScreens) ordem[s.DeviceName] = s.Primary ? int.MinValue : s.Bounds.X;
        novas.Sort((a, b) => (ordem.ContainsKey(a.gdi) ? ordem[a.gdi] : 0).CompareTo(ordem.ContainsKey(b.gdi) ? ordem[b.gdi] : 0));
        bool diferente;
        lock (trava)
        {
            // values changed in the meantime win over what was just read
            foreach (var t in novas)
            {
                if (pedidos.ContainsKey(t.id + "|ddc")) t.brilho = pedidos[t.id + "|ddc"];
                if (pedidos.ContainsKey(t.id + "|sdr")) t.sdr = pedidos[t.id + "|sdr"];
            }
            diferente = Resumo(novas) != Resumo(telas);
            foreach (var t in telas) if (t.fisicos != null) DestroyPhysicalMonitors((uint)t.fisicos.Length, t.fisicos);
            telas = novas;
        }
        if (diferente) Log.Escrever("screens: " + (novas.Count == 0 ? "none found" : Resumo(novas)));
        if (diferente && mudou != null) mudou();
    }
    static string Resumo(List<Tela> l) { var s = new StringBuilder(); foreach (var t in l) s.Append(t.id + t.nome + t.brilho + "/" + t.sdr + ";"); return s.ToString(); }

    static void LerDdc(Tela t)
    {
        Screen tela = Array.Find(Screen.AllScreens, s => s.DeviceName == t.gdi); if (tela == null) return;
        var p = new Pt { x = tela.Bounds.X + tela.Bounds.Width / 2, y = tela.Bounds.Y + tela.Bounds.Height / 2 };
        IntPtr h = MonitorFromPoint(p, 0); uint n;
        if (h == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(h, out n) || n == 0) return;
        var f = new Fisico[n];
        if (!GetPhysicalMonitorsFromHMONITOR(h, n, f)) return;
        if (t.indice >= n) { DestroyPhysicalMonitors(n, f); return; }
        uint min, atual, max;
        for (int tentativa = 0; tentativa < 2; tentativa++) // some monitors miss the first question
            if (GetMonitorBrightness(f[t.indice].h, out min, out atual, out max) && max > min)
            {
                t.fisicos = f; t.min = min; t.max = max;
                t.brilho = (int)Math.Round((atual - min) * 100.0 / (max - min));
                return;
            }
        DestroyPhysicalMonitors(n, f); // no DDC/CI: the monitor only has its own buttons
    }
}

/* asks GitHub every hour whether there is a newer release; it installs it by itself (setting on, window closed) or with the Update button */
static class Atualizacao
{
    public const string PROJETO = "https://github.com/lealbbruno/WinQuickPanel", PAGINA = PROJETO + "/releases/latest";
    public static readonly Version Versao = Assembly.GetExecutingAssembly().GetName().Version;
    public static volatile string Estado = ""; // procurando (checking), atual (up to date), nova (newer one available), erro, baixando (updating) or falhou (update failed)
    public static volatile string Nova = ""; // the newer version, like "1.0.5"
    static DateTime ultima = DateTime.MinValue; static int quieto;

    // opening the panel also looks, at most once an hour
    public static void AoAbrir(Action achou)
    {
        if ((DateTime.UtcNow - ultima).TotalHours < 1 || Estado == "procurando" || Estado == "baixando" || Interlocked.Exchange(ref quieto, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { string antes = Estado; Procurar(); if (Estado == "nova") achou(); else if (Estado == "erro") Estado = antes; }
            finally { quieto = 0; }
        });
    }

    public static void ProcurarAgora(Action mudou)
    {
        if (Estado == "procurando") return;
        Estado = "procurando"; mudou();
        System.Threading.Tasks.Task.Run(() => { Procurar(); mudou(); });
    }
    public static void Iniciar(Action achou)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                if ((DateTime.UtcNow - ultima).TotalHours >= 1 && Estado != "baixando")
                {
                    string antes = Estado; Procurar();
                    if (Estado == "nova") achou(); else Estado = antes; // only speaks up when there is something new
                }
                // "Update automatically": a new version is installed as soon as the panel is closed; the program comes back in the tray
                try { if (Estado == "nova" && Sozinho != null && Sozinho()) { Log.Escrever("update: installing by itself"); Instalar(achou, false); } }
                catch (Exception e) { Log.Escrever("update: " + e.Message); }
                Thread.Sleep(600000); // every 10 minutes; without internet, the daily check simply tries again later
            }
        });
        t.IsBackground = true; t.Start();
    }
    /* the Update button: downloads the installer of the latest release and runs it without windows; the installer closes
       this program, replaces the files (shortcuts and icons included) and opens it again. Any failure falls back to the page */
    public static Func<bool> Sozinho; // may it update by itself right now (setting on, panel closed)
    public static void Instalar(Action mudou, bool abrir = true)
    {
        if (Estado == "baixando") return;
        Estado = "baixando"; mudou();
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                string setup = Path.Combine(Path.GetTempPath(), "WinQuickPanel-Setup-" + (Nova == "" ? "novo" : Nova) + ".exe");
                using (var w = new System.Net.WebClient()) { w.Headers.Add("User-Agent", "WinQuickPanel"); w.DownloadFile(PROJETO + "/releases/latest/download/WinQuickPanel-Setup.exe", setup); }
                // only a real installer of a newer version runs
                var info = FileVersionInfo.GetVersionInfo(setup); Version v;
                bool teste = Array.IndexOf(Environment.GetCommandLineArgs(), "--teste-atualizar") > 0; // checks the download, installs nothing
                bool certo = new FileInfo(setup).Length > 500000 && Version.TryParse((info.FileVersion ?? "").Trim(), out v) && (new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0)) > Versao || teste);
                if (!certo) throw new Exception("the download is not a newer installer (" + info.FileVersion + ")");
                if (!abrir && (Sozinho == null || !Sozinho())) { Estado = "nova"; File.Delete(setup); Log.Escrever("update: panel opened or setting turned off, installing later"); mudou(); return; } // the panel opened during the download
                if (teste) { Log.Escrever("TESTE update: downloaded " + info.FileVersion + ", " + new FileInfo(setup).Length + " bytes, would run it now"); File.Delete(setup); return; }
                Log.Escrever("update: installing " + info.FileVersion);
                using (var instalador = Process.Start(new ProcessStartInfo(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /abrir=" + (abrir ? "--open" : "--bandeja")) { UseShellExecute = false }))
                {
                    // a working installer closes this program; still here after it ends (or after 5 minutes) means it failed
                    bool acabou = instalador.WaitForExit(300000);
                    throw new Exception(acabou ? "the installer ended without updating (code " + instalador.ExitCode + ")" : "the installer took too long");
                }
            }
            catch (Exception e) { Estado = "falhou"; Log.Escrever("update: " + e.Message); mudou(); }
        });
    }
    static void Procurar()
    {
        try { Estado = TemNova() ? "nova" : "atual"; ultima = DateTime.UtcNow; }
        catch (Exception e) { Estado = "erro"; Log.Escrever("update: " + e.Message); }
    }
    static bool TemNova()
    {
        System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
        // the page redirects to the latest release; unlike the API, it has no hourly limit per address
        var w = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(PAGINA);
        w.Method = "HEAD"; w.AllowAutoRedirect = false; w.UserAgent = "WinQuickPanel"; w.Timeout = 15000;
        using (var r = w.GetResponse())
        {
            string destino = r.Headers["Location"] ?? "", tag = destino.Substring(destino.LastIndexOf('/') + 1).TrimStart('v'); Version v;
            bool tem = Version.TryParse(tag + ".0", out v) && v > Versao;
            Nova = tem ? tag : "";
            return tem;
        }
    }
}

/* how much of each AI plan was used (Claude, Codex, Gemini), read with the sign-in each tool already keeps on this PC.
   Off until turned on in Settings. Tokens are only read: never renewed, saved or written to the log */
static class ConsumoIA
{
    static readonly string Casa = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string Arquivo = Path.Combine(Log.Pasta, "ai-usage.json"); // last reading, so the cards are there as soon as the panel opens
    static readonly object trava = new object();
    static List<Dic> contas; static int lendo; static DateTime leituraEm = DateTime.MinValue;
    static bool existe; static DateTime existeEm = DateTime.MinValue;
    static readonly Dictionary<string, string> erros = new Dictionary<string, string>();
    static readonly bool Demo = Array.IndexOf(Environment.GetCommandLineArgs(), "--demo") > 0;

    // is there any signed-in tool on this PC (decides whether the setting shows up)
    public static bool Existe
    {
        get
        {
            if ((DateTime.UtcNow - existeEm).TotalMinutes > 5) { existeEm = DateTime.UtcNow; try { existe = PastasClaude().Count > 0 || ExeCodex() != null || File.Exists(ExeAgy); } catch { existe = false; } }
            return existe || Demo;
        }
    }
    public static List<Dic> Estado()
    {
        if (Demo) return Exemplo();
        lock (trava)
        {
            if (contas == null)
            {
                contas = new List<Dic>();
                try { if (File.Exists(Arquivo)) contas = new JavaScriptSerializer().Deserialize<List<Dic>>(File.ReadAllText(Arquivo)) ?? contas; } catch (Exception e) { Log.Escrever("AI usage: " + e.Message); }
            }
            return new List<Dic>(contas);
        }
    }
    // reads everything in the background, at most once every 3 minutes
    public static void Ler(Action mudou)
    {
        if (Demo || (DateTime.UtcNow - leituraEm).TotalMinutes < 3 || Interlocked.Exchange(ref lendo, 1) == 1) return;
        leituraEm = DateTime.UtcNow;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var antes = Estado(); var fontes = new List<KeyValuePair<string, Func<Dic>>>();
                var pastas = PastasClaude(); var vazias = new Dictionary<string, Dic>(); // a Claude account never read yet still gets its card
                for (int i = 0; i < pastas.Count; i++)
                {
                    string pasta = pastas[i], nome = pastas.Count > 1 ? "Claude " + (char)('A' + i) : "Claude", app = AppDoClaude(pasta);
                    fontes.Add(new KeyValuePair<string, Func<Dic>>("claude:" + Path.GetFileName(pasta), () => Conta("claude", nome, app, () => LerClaude(pasta))));
                    vazias["claude:" + Path.GetFileName(pasta)] = new Dic { { "id", "claude" }, { "n", nome }, { "app", app }, { "h", null }, { "s", null }, { "lido", 0L }, { "chave", "claude:" + Path.GetFileName(pasta) } };
                }
                string codex = ExeCodex();
                if (codex != null) fontes.Add(new KeyValuePair<string, Func<Dic>>("codex", () => Conta("codex", "Codex", codex.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) >= 0 ? "Antigravity" : codex.IndexOf(".vscode", StringComparison.OrdinalIgnoreCase) >= 0 ? "VS Code" : "", () => LerCodex(codex))));
                if (File.Exists(ExeAgy)) fontes.Add(new KeyValuePair<string, Func<Dic>>("gemini", () => Conta("gemini", "Gemini", "Antigravity", LerGemini)));
                var tarefas = new List<System.Threading.Tasks.Task<Dic>>();
                foreach (var f in fontes)
                {
                    string chave = f.Key; var ler = f.Value;
                    tarefas.Add(System.Threading.Tasks.Task.Run(() =>
                    {
                        string erro = ""; Dic d = null;
                        try { d = ler(); d["chave"] = chave; } catch (Exception e) { erro = e.Message; }
                        lock (erros) { string velho; erros.TryGetValue(chave, out velho); if ((velho ?? "") != erro) { erros[chave] = erro; Log.Escrever("AI usage, " + chave + ": " + (erro == "" ? "ok" : erro)); } }
                        return d ?? antes.Find(x => x.ContainsKey("chave") && (string)x["chave"] == chave) ?? (vazias.ContainsKey(chave) ? vazias[chave] : null); // no answer: keeps the last reading, which shows its age
                    }));
                }
                var novas = new List<Dic>(); foreach (var t in tarefas) if (t.Result != null) novas.Add(t.Result);
                lock (trava) { contas = novas; Directory.CreateDirectory(Log.Pasta); File.WriteAllText(Arquivo, new JavaScriptSerializer().Serialize(novas)); }
                mudou();
            }
            catch (Exception e) { Log.Escrever("AI usage: " + e.Message); }
            finally { lendo = 0; }
        });
    }
    static long Agora { get { return Ms(DateTime.UtcNow); } }
    static long Ms(DateTime utc) { return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
    static Dic Conta(string id, string nome, string app, Func<Dic> ler)
    {
        var d = ler(); d["id"] = id; d["n"] = nome; d["app"] = app; d["lido"] = Agora;
        return d;
    }
    // one limit: % used, when it starts over (ms, 0 = not started) and how many hours it lasts
    static Dic Medida(double usado, long zera, double horas) { return new Dic { { "u", Math.Max(0, Math.Min(100, (int)Math.Round(usado))) }, { "z", zera }, { "j", horas } }; }
    static Dic Sub(Dic d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o as Dic : null; }

    /* Claude Code: ~/.claude and, for a second account, ~/.claude-something (CLAUDE_CONFIG_DIR) */
    static Dic Login(string pasta)
    {
        string f = Path.Combine(pasta, ".credentials.json");
        if (!File.Exists(f)) return null;
        // the parser's error quotes the text it read, tokens included (a file caught half-written while Claude Code renews it):
        // never let that message reach the log
        try { return Sub(new JavaScriptSerializer().Deserialize<Dic>(File.ReadAllText(f)), "claudeAiOauth"); }
        catch { throw new Exception("couldn't read the sign-in file (it may be being renewed)"); }
    }
    static List<string> PastasClaude()
    {
        var l = new List<string>(); var todas = new List<string> { Path.Combine(Casa, ".claude") };
        var outras = Directory.GetDirectories(Casa, ".claude-*"); Array.Sort(outras, StringComparer.OrdinalIgnoreCase); todas.AddRange(outras);
        foreach (var p in todas)
            try
            {
                // refreshTokenExpiresAt is not checked: past it the account still works until the access token ends, and its card must stay
                var o = Login(p);
                if (o != null && o.ContainsKey("accessToken")) l.Add(p);
            }
            catch { l.Add(p); } // file caught half-written: the account is there, its card keeps the last reading
        return l;
    }
    // the editor whose settings point to this folder; the default folder belongs to VS Code when its extension is there
    static string AppDoClaude(string pasta)
    {
        string nome = Path.GetFileName(pasta);
        if (nome == ".claude")
        {
            string ext = Path.Combine(Casa, ".vscode", "extensions");
            return Directory.Exists(ext) && Directory.GetDirectories(ext, "anthropic.claude-code-*").Length > 0 ? "VS Code" : "Claude Code";
        }
        string dados = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var e in new[] { new[] { "Antigravity IDE", "Antigravity" }, new[] { "Antigravity", "Antigravity" }, new[] { "Code", "VS Code" }, new[] { "Cursor", "Cursor" } })
            try { string f = Path.Combine(dados, e[0], "User", "settings.json"); if (File.Exists(f) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), System.Text.RegularExpressions.Regex.Escape(nome) + "[\"/\\\\]")) return e[1]; } catch { }
        return nome.Substring(8); // ".claude-work" -> "work"
    }
    static Dic LerClaude(string pasta)
    {
        var o = Login(pasta);
        // only Claude Code renews its sign-in: renewing it here could sign it out
        if (Convert.ToInt64(o["expiresAt"]) < Agora) throw new Exception("sign-in waiting for Claude Code to renew it");
        System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
        var w = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://api.anthropic.com/api/oauth/usage");
        w.AllowAutoRedirect = false; w.UserAgent = "WinQuickPanel"; w.Timeout = 15000; w.ReadWriteTimeout = 15000; // Timeout covers only the headers: a slow body would hold every card for 5 minutes
        w.Headers["Authorization"] = "Bearer " + (string)o["accessToken"]; w.Headers["anthropic-beta"] = "oauth-2025-04-20";
        Dic d;
        using (var r = w.GetResponse()) using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) d = new JavaScriptSerializer().Deserialize<Dic>(s.ReadToEnd());
        Func<string, double, Dic> medida = (k, horas) =>
        {
            var m = Sub(d, k); if (m == null || m["utilization"] == null) return null;
            string z = m.ContainsKey("resets_at") ? Convert.ToString(m["resets_at"]) : "";
            return Medida(Convert.ToDouble(m["utilization"]), z == "" ? 0 : Ms(DateTimeOffset.Parse(z, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime), horas);
        };
        return new Dic { { "h", medida("five_hour", 5) }, { "s", medida("seven_day", 168) } };
    }

    /* Codex: its own program answers (the one inside the editor extension, or the npm one) */
    static string ExeCodex()
    {
        if (!File.Exists(Path.Combine(Casa, ".codex", "auth.json"))) return null;
        string melhor = null; DateTime data = DateTime.MinValue;
        foreach (var p in new[] { ".vscode", ".antigravity-ide", ".antigravity", ".cursor" })
        {
            string ext = Path.Combine(Casa, p, "extensions"); if (!Directory.Exists(ext)) continue;
            foreach (var x in Directory.GetDirectories(ext, "openai.chatgpt-*"))
            {
                string f = Path.Combine(x, "bin", "windows-x86_64", "codex.exe");
                if (File.Exists(f) && File.GetLastWriteTimeUtc(f) > data) { melhor = f; data = File.GetLastWriteTimeUtc(f); }
            }
            if (melhor != null) return melhor;
        }
        string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai");
        if (Directory.Exists(npm)) foreach (var f in Directory.GetFiles(npm, "codex.exe", SearchOption.AllDirectories)) return f;
        return null;
    }
    static Dic LerCodex(string exe)
    {
        var i = new ProcessStartInfo(exe, "app-server") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Casa };
        using (var p = Process.Start(i))
        using (new System.Threading.Timer(x => { try { p.Kill(); } catch { } }, null, 25000, Timeout.Infinite))
            try
            {
                Action<string> dizer = t => { var b = Encoding.UTF8.GetBytes(t + "\n"); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.BaseStream.Flush(); };
                dizer("{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"WinQuickPanel\",\"version\":\"1\"}}}");
                string linha; var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                while ((linha = p.StandardOutput.ReadLine()) != null)
                {
                    var o = json.Deserialize<Dic>(linha); object id;
                    if (!o.TryGetValue("id", out id) || o.ContainsKey("method")) continue;
                    if (Convert.ToString(id) == "1") { dizer("{\"method\":\"initialized\"}"); dizer("{\"id\":2,\"method\":\"account/rateLimits/read\"}"); continue; }
                    if (Convert.ToString(id) != "2") continue;
                    var lim = Sub(Sub(o, "result"), "rateLimits"); if (lim == null) throw new Exception("no limits in the answer");
                    var d = new Dic { { "h", null }, { "s", null } };
                    foreach (var k in new[] { "primary", "secondary" })
                    {
                        var m = Sub(lim, k); if (m == null) continue;
                        double horas = m.ContainsKey("windowDurationMins") && m["windowDurationMins"] != null ? Convert.ToDouble(m["windowDurationMins"]) / 60 : k == "primary" ? 5 : 168;
                        double usado = Convert.ToDouble(m["usedPercent"]); long zera = m.ContainsKey("resetsAt") && m["resetsAt"] != null ? Convert.ToInt64(m["resetsAt"]) * 1000 : 0;
                        d[horas <= 24 ? "h" : "s"] = Medida(usado, usado <= 0 ? 0 : zera, horas); // with nothing used, the window hasn't started: its end just moves along
                    }
                    return d;
                }
                throw new Exception("no answer");
            }
            finally { try { if (!p.HasExited) p.Kill(); } catch { } }
    }

    /* Gemini: "agy usage", the Antigravity command line. It spends no tokens */
    static readonly string ExeAgy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
    static Dic LerGemini()
    {
        var i = new ProcessStartInfo(ExeAgy, "usage --json") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Casa };
        // without this, every so often agy starts "agy --bg-updater" in a console of its own, which flashes on screen
        // ("1" is ignored; it takes "true"). Antigravity keeps updating itself when the person uses it
        i.EnvironmentVariables["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        using (var p = Process.Start(i))
        using (new System.Threading.Timer(x => { try { p.Kill(); } catch { } }, null, 25000, Timeout.Infinite))
        {
            p.StandardInput.Close();
            string t = p.StandardOutput.ReadToEnd().Trim(); if (!t.StartsWith("{")) throw new Exception("no answer (signed in?)");
            var dados = Sub(Sub(new JavaScriptSerializer().Deserialize<Dic>(t), "command"), "data"); object grupos;
            if (dados == null || !dados.TryGetValue("groups", out grupos)) throw new Exception("no limits in the answer");
            var d = new Dic { { "h", null }, { "s", null } };
            foreach (Dic g in (System.Collections.IEnumerable)grupos)
                foreach (Dic b in (System.Collections.IEnumerable)g["buckets"])
                {
                    if (!Convert.ToString(b["id"]).StartsWith("gemini")) continue;
                    bool semana = Convert.ToString(b["window"]) == "weekly"; object z;
                    double usado = 100 - 100 * Convert.ToDouble(b["remaining_fraction"]);
                    long zera = b.TryGetValue("reset_time", out z) && z != null && usado > 0 ? Ms(DateTimeOffset.Parse(Convert.ToString(z), System.Globalization.CultureInfo.InvariantCulture).UtcDateTime) : 0;
                    d[semana ? "s" : "h"] = Medida(usado, zera, semana ? 168 : 5);
                }
            if (d["h"] == null && d["s"] == null) throw new Exception("no Gemini limit in the answer");
            return d;
        }
    }
    // --demo: made-up numbers for the pictures
    static List<Dic> Exemplo()
    {
        long a = Agora; const long H = 3600000;
        Func<string, string, string, Dic, Dic, Dic> c = (id, n, app, h, s) => new Dic { { "id", id }, { "n", n }, { "app", app }, { "h", h }, { "s", s }, { "lido", a } };
        return new List<Dic> {
            c("claude", "Claude A", "VS Code", Medida(38, a + 3 * H, 5), Medida(52, a + 60 * H, 168)), c("claude", "Claude B", "Antigravity", Medida(12, a + 2 * H, 5), Medida(71, a + 67 * H, 168)),
            c("codex", "Codex", "VS Code", Medida(64, a + H, 5), Medida(30, a + 110 * H, 168)), c("gemini", "Gemini", "Antigravity", null, Medida(24, a + 120 * H, 168)) };
    }
}

static class Log
{
    public static string Pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinQuickPanel");
    public static void Escrever(string t)
    {
        try
        {
            Directory.CreateDirectory(Pasta);
            string f = Path.Combine(Pasta, "log.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 500000) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("dd/MM HH:mm:ss ") + t + Environment.NewLine);
        }
        catch { }
    }
}

/* Wi-Fi and Bluetooth: the same radio switches Windows uses */
static class Radios
{
    // waits for the Windows operation to finish (no await: the old compiler doesn't accept it here)
    static T Esperar<T>(Windows.Foundation.IAsyncOperation<T> op)
    {
        for (int i = 0; op.Status == Windows.Foundation.AsyncStatus.Started && i < 250; i++) Thread.Sleep(20);
        return op.GetResults();
    }
    static Radio Achar(RadioKind tipo)
    {
        foreach (var r in Esperar(Radio.GetRadiosAsync())) if (r.Kind == tipo) return r;
        return null;
    }
    static RadioKind Tipo(string k) { return k == "wifi" ? RadioKind.WiFi : RadioKind.Bluetooth; }
    // any radio at all, mobile data included; true when the list couldn't be read (a failed reading proves nothing)
    public static bool Algum() { try { return Esperar(Radio.GetRadiosAsync()).Count > 0; } catch { return true; } }
    public static bool? Ligado(string k)
    {
        try { var r = Achar(Tipo(k)); return r == null ? (bool?)null : r.State == RadioState.On; }
        catch (Exception e) { Log.Escrever("radio: " + e.Message); return null; }
    }
    public static void Definir(string k, bool ligar)
    {
        var r = Achar(Tipo(k));
        if (r == null) throw new Exception(Idioma.T("rádio não encontrado", "radio not found"));
        var res = Esperar(r.SetStateAsync(ligar ? RadioState.On : RadioState.Off));
        if (res != RadioAccessStatus.Allowed) throw new Exception(Idioma.T("o Windows não permitiu (", "Windows didn't allow it (") + res + ")");
    }
}

/* Airplane mode: the system-wide switch behind the Windows button (not documented). Windows turns the radios off by itself
   and, when airplane mode ends, turns back on the ones that were on before */
static class ModoAviao
{
    [ComImport, Guid("db3afbfb-08e6-46c6-aa70-bf9a34c30ab7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRadioManager
    {
        [PreserveSig] int IsRMSupported(out uint sim);
        [PreserveSig] int GetUIRadioInstances(out IntPtr lista);
        [PreserveSig] int GetSystemRadioState(out int radios, out int x, out int motivo); // radios: 1 = allowed, 0 = airplane mode
        [PreserveSig] int SetSystemRadioState(int radios);
    }
    static T Com<T>(Func<IRadioManager, T> usar)
    {
        object o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6")));
        try { return usar((IRadioManager)o); } finally { Marshal.ReleaseComObject(o); }
    }
    static bool falhou; // logs the first failure only: the state is read every time the panel refreshes
    // --teste-aviao-falso: a made-up switch, to check slow answers and failures without dropping the network
    public class Falso { public bool Ligado; public int Gravacoes, MudoMs; public DateTime MudoAte; }
    public static Falso Teste;
    public static bool? Ligado() // null: couldn't be read, or this Windows doesn't have it
    {
        if (Teste != null) return DateTime.Now < Teste.MudoAte ? (bool?)null : Teste.Ligado;
        try
        {
            return Com(r =>
            {
                uint sim; int radios, x, motivo;
                int hr = r.IsRMSupported(out sim); if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                if (sim == 0) return (bool?)null;
                hr = r.GetSystemRadioState(out radios, out x, out motivo); if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                return radios == 0;
            });
        }
        catch (Exception e) { if (!falhou) Log.Escrever("airplane mode: " + e.Message); falhou = true; return null; }
    }
    public static void Definir(bool ligar)
    {
        if (Teste != null) { Thread.Sleep(300); Teste.Ligado = ligar; Teste.Gravacoes++; Teste.MudoAte = DateTime.Now.AddMilliseconds(Teste.MudoMs); }
        else { int hr = Com(r => r.SetSystemRadioState(ligar ? 0 : 1)); if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        var espera = Stopwatch.StartNew(); // Windows may take a moment to report the new state
        while (Ligado() != ligar) { if (espera.ElapsedMilliseconds > 2000) throw new Exception("not confirmed in 2 s"); Thread.Sleep(50); }
    }
}

/* Wi-Fi network and Bluetooth device lists */
static class Listas
{
    static string Netsh(string args)
    {
        var i = new ProcessStartInfo("netsh.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage) };
        using (var p = Process.Start(i)) { string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(8000); return s; }
    }
    // asks Windows directly whether this network is the one connected; null when the answer couldn't be read (a failed reading proves nothing)
    static bool? Conectada(string nome)
    {
        bool leu = false, ligada = false;
        foreach (var l in Netsh("wlan show interfaces").Split('\n'))
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s+(Name|Nome)\s+:")) leu = true;
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s+SSID\s+:") && Depois(l) == nome) ligada = true;
        }
        return leu ? ligada : (bool?)null;
    }
    static string Depois(string linha) { int i = linha.IndexOf(':'); return i < 0 ? "" : linha.Substring(i + 1).Trim(); }

    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint versao, IntPtr r, out uint negociada, out IntPtr h);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr h, IntPtr r);
    [DllImport("wlanapi.dll")] static extern uint WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr lista);
    [DllImport("wlanapi.dll")] static extern uint WlanScan(IntPtr h, ref Guid placa, IntPtr ssid, IntPtr dados, IntPtr r);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

    // asks Windows for a fresh network scan (netsh alone only shows the last one)
    public static void ProcurarRedes()
    {
        uint v; IntPtr h, lista;
        if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return;
        if (WlanEnumInterfaces(h, IntPtr.Zero, out lista) == 0)
        {
            for (int i = 0; i < Marshal.ReadInt32(lista); i++)
            {
                Guid g = (Guid)Marshal.PtrToStructure(IntPtr.Add(lista, 8 + i * 532), typeof(Guid));
                WlanScan(h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            }
            WlanFreeMemory(lista);
        }
        WlanCloseHandle(h, IntPtr.Zero);
    }

    public static List<Dic> Wifi()
    {
        var salvas = new List<string>();
        foreach (var l in Netsh("wlan show profiles").Split('\n'))
            if (l.Contains(":") && Depois(l) != "") salvas.Add(Depois(l));
        string atual = "";
        foreach (var l in Netsh("wlan show interfaces").Split('\n'))
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s+SSID\s+:")) atual = Depois(l);
        var redes = new Dictionary<string, Dic>(); Dic r = null;
        foreach (var l in Netsh("wlan show networks mode=bssid").Split('\n'))
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(l, @"^SSID \d+ :"))
            {
                string n = Depois(l); r = null;
                if (n == "") continue;
                r = new Dic { { "nome", n }, { "sinal", 0 }, { "aberta", false }, { "tipo", "" }, { "salva", salvas.Contains(n) }, { "ligado", n == atual } };
                redes[n] = r;
            }
            else if (r != null)
            {
                var m = System.Text.RegularExpressions.Regex.Match(l, @":\s*(\d+)%");
                if (m.Success) r["sinal"] = Math.Max((int)r["sinal"], int.Parse(m.Groups[1].Value));
                if (System.Text.RegularExpressions.Regex.IsMatch(l, @":\s*(Aberta|Open)\s*$")) r["aberta"] = true;
                var w = System.Text.RegularExpressions.Regex.Match(l, @":\s*(WPA[23]?)\S*(Personal|Pessoal)");
                if (w.Success) r["tipo"] = w.Groups[1].Value;
            }
        }
        // while connecting, Windows empties its list of nearby networks for a while: networks seen in the last 2 minutes stay in the panel
        lock (vistas)
        {
            foreach (var x in redes) vistas[x.Key] = new KeyValuePair<Dic, DateTime>(x.Value, DateTime.Now);
            foreach (var x in new List<string>(vistas.Keys))
            {
                var v = vistas[x];
                if ((DateTime.Now - v.Value).TotalMinutes > 2) { vistas.Remove(x); continue; }
                if (redes.ContainsKey(x)) continue;
                var copia = new Dic(v.Key); copia["ligado"] = x == atual; copia["salva"] = salvas.Contains(x);
                redes[x] = copia;
            }
        }
        var lista = new List<Dic>(redes.Values);
        lista.Sort((a, b) => (bool)a["ligado"] != (bool)b["ligado"] ? ((bool)a["ligado"] ? -1 : 1) : (int)b["sinal"] - (int)a["sinal"]);
        return lista;
    }
    static readonly Dictionary<string, KeyValuePair<Dic, DateTime>> vistas = new Dictionary<string, KeyValuePair<Dic, DateTime>>();
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    static extern uint WlanSetProfile(IntPtr h, ref Guid placa, uint flags, string xml, string seguranca, bool substituir, IntPtr r, out uint motivo);

    static bool Criar(string xml)
    {
        uint v, motivo; IntPtr h, lista; bool ok = false;
        if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return false;
        if (WlanEnumInterfaces(h, IntPtr.Zero, out lista) == 0)
        {
            if (Marshal.ReadInt32(lista) > 0)
            {
                Guid g = (Guid)Marshal.PtrToStructure(IntPtr.Add(lista, 8), typeof(Guid));
                ok = WlanSetProfile(h, ref g, 2, xml, null, true, IntPtr.Zero, out motivo) == 0; // 2: for this user only
            }
            WlanFreeMemory(lista);
        }
        WlanCloseHandle(h, IntPtr.Zero);
        return ok;
    }

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern uint WlanDeleteProfile(IntPtr h, ref Guid placa, string nome, IntPtr r);
    // deletes the profile with exactly this name (netsh would take "*" in a name as "any")
    static void Apagar(string nome)
    {
        uint v; IntPtr h, lista;
        if (WlanOpenHandle(2, IntPtr.Zero, out v, out h) != 0) return;
        if (WlanEnumInterfaces(h, IntPtr.Zero, out lista) == 0)
        {
            for (int i = 0; i < Marshal.ReadInt32(lista); i++)
            {
                Guid g = (Guid)Marshal.PtrToStructure(IntPtr.Add(lista, 8 + i * 532), typeof(Guid)); // 532 = size of WLAN_INTERFACE_INFO
                WlanDeleteProfile(h, ref g, nome, IntPtr.Zero);
            }
            WlanFreeMemory(lista);
        }
        WlanCloseHandle(h, IntPtr.Zero);
    }

    // returns "" on success, or what to tell the user
    public static string ConectarWifi(string nome, string senha, bool ligar)
    {
        if (nome.Contains("\"")) return Idioma.T("Essa rede tem um nome que o painel não consegue usar", "This network's name can't be used by the panel");
        if (!ligar)
        {
            // asks Windows directly first: only a sure "not connected" skips the command (a failed reading doesn't)
            if (Conectada(nome) == false) return "";
            Netsh("wlan disconnect");
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(500);
                if (Conectada(nome) == false) return "";
            }
            return Idioma.T("Não desconectou", "Couldn't disconnect");
        }
        var r = Wifi().Find(i => (string)i["nome"] == nome);
        if (r == null) return Idioma.T("A rede sumiu da lista", "The network is no longer in the list");
        bool nova = !(bool)r["salva"];
        // the click says what it wants: if Windows already got there by itself (auto-connect), there's nothing to do
        if ((bool)r["ligado"]) return "";
        if (nova)
        {
            bool aberta = (bool)r["aberta"]; string tipo = (string)r["tipo"];
            if (!aberta && tipo == "") return Idioma.T("Esse tipo de rede (empresarial) precisa ser configurado no Windows", "This type of network (enterprise) has to be set up in Windows");
            if (!aberta && senha.Length < 8) return Idioma.T("A senha tem pelo menos 8 caracteres", "The password has at least 8 characters");
            string n = System.Security.SecurityElement.Escape(nome);
            string seg = aberta ? "<authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption>"
                : "<authEncryption><authentication>" + (tipo == "WPA3" ? "WPA3SAE" : tipo == "WPA" ? "WPAPSK" : "WPA2PSK") + "</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>"
                  + "<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>" + System.Security.SecurityElement.Escape(senha) + "</keyMaterial></sharedKey>";
            if (!Criar("<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>" + n + "</name><SSIDConfig><SSID><name>" + n
                + "</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security>" + seg + "</security></MSM></WLANProfile>"))
                return Idioma.T("O Windows não aceitou os dados dessa rede", "Windows didn't accept this network's details");
        }
        Netsh("wlan connect name=\"" + nome + "\"");
        for (int i = 0; i < 12; i++)
        {
            Thread.Sleep(1000);
            var a = Wifi().Find(x => (string)x["nome"] == nome);
            if (a != null && (bool)a["ligado"]) return "";
        }
        if (nova) Apagar(nome); // doesn't keep a wrong password stored
        return nova ? Idioma.T("Não conectou. Confira a senha", "Couldn't connect. Check the password") : Idioma.T("Não conectou", "Couldn't connect");
    }

    // deletes the saved network (and disconnects, if it's the one in use); "" on success
    public static string EsquecerWifi(string nome)
    {
        Apagar(nome);
        Thread.Sleep(800);
        var r = Wifi().Find(i => (string)i["nome"] == nome);
        return r != null && (bool)r["salva"] ? Idioma.T("O Windows não deixou esquecer essa rede", "Windows didn't allow forgetting this network") : "";
    }

    // unpairs the device of this row: its classic and Low Energy entries share the address, while
    // another device with the same name (two identical headsets) has a different one and stays; "" on success
    public static string RemoverBluetooth(string nome, string endereco)
    {
        bool achou = false, falhou = false;
        // the address of the row the person confirmed; asking the list again could find another device that connected meanwhile
        string alvo = (endereco ?? "").ToLowerInvariant();
        // without the address the device can't be told apart for sure: better not to remove anything than the wrong one
        if (alvo == "") return Idioma.T("Não deu para identificar ", "Couldn't identify ") + nome + Idioma.T(". Remova pelas Configurações do Windows", ". Remove it in Windows Settings");
        foreach (var sel in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
            foreach (var d in Esperar(DeviceInformation.FindAllAsync(sel, new[] { "System.Devices.Aep.DeviceAddress" })))
            {
                object e; string end = d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out e) ? Convert.ToString(e).ToLowerInvariant() : "";
                if (d.Name == nome && end == alvo)
                {
                    achou = true;
                    var r = Esperar(d.Pairing.UnpairAsync()).Status;
                    if (r != DeviceUnpairingResultStatus.Unpaired && r != DeviceUnpairingResultStatus.AlreadyUnpaired) { falhou = true; Log.Escrever("bluetooth: unpair " + nome + ": " + r); }
                }
            }
        return !achou ? Idioma.T("O aparelho sumiu da lista", "The device is no longer in the list") : falhou ? Idioma.T("O Windows não deixou remover ", "Windows didn't allow removing ") + nome : "";
    }

    public static T Esperar<T>(Windows.Foundation.IAsyncOperation<T> op)
    {
        for (int i = 0; op.Status == Windows.Foundation.AsyncStatus.Started && i < 500; i++) Thread.Sleep(20);
        return op.GetResults();
    }
    public static List<Dic> Bluetooth()
    {
        var achados = new Dictionary<string, Dic>();
        var seletores = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) };
        for (int i = 0; i < 2; i++)
            foreach (var d in Esperar(DeviceInformation.FindAllAsync(seletores[i], new[] { "System.Devices.Aep.IsConnected", "System.Devices.Aep.DeviceAddress" })))
            {
                object c; bool ligado = d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out c) && c is bool && (bool)c;
                if (d.Name == "") continue;
                object e; string end = d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out e) ? Convert.ToString(e) : "";
                if (!achados.ContainsKey(d.Name)) achados[d.Name] = new Dic { { "nome", d.Name }, { "ligado", ligado }, { "audio", i == 0 }, { "end", end } };
                else if (ligado && !(bool)achados[d.Name]["ligado"]) { achados[d.Name]["ligado"] = true; achados[d.Name]["end"] = end; } // the row shows the connected one, so it acts on that one (no address: unknown, and Remove refuses)
            }
        var dados = DadosBluetooth.Ler();
        foreach (var x in achados)
        {
            DadosBluetooth.Dispositivo d;
            if (!dados.TryGetValue(x.Key, out d)) continue;
            if (d.Bateria.HasValue) x.Value["bateria"] = d.Bateria.Value;
            var vistoEm = d.VistoEm;
            if (vistoEm.HasValue) x.Value["vistoEm"] = vistoEm.Value.ToString("o");
        }
        var lista = new List<Dic>(achados.Values);
        lista.Sort((a, b) => (bool)a["ligado"] != (bool)b["ligado"] ? ((bool)a["ligado"] ? -1 : 1) : string.Compare((string)a["nome"], (string)b["nome"]));
        return lista;
    }
}

/* music: what Windows knows about the program that is playing (Deezer, Spotify, browser...) */
static class Musica
{
    static GlobalSystemMediaTransportControlsSessionManager gerente;
    // --demo: a made-up track, for the README pictures
    public static Dic Exemplo()
    {
        using (var b = new Bitmap(120, 120)) using (var g = Graphics.FromImage(b)) using (var m = new MemoryStream())
        using (var fundo = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 120, 120), Color.FromArgb(255, 140, 90), Color.FromArgb(90, 60, 200), 60f))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillRectangle(fundo, 0, 0, 120, 120); g.FillEllipse(Brushes.White, 38, 30, 44, 44);
            b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
            return new Dic { { "titulo", "Evening Lights" }, { "artista", "Sample Artist" }, { "capa", Convert.ToBase64String(m.ToArray()) }, { "fonte", "Spotify" }, { "tocando", true }, { "pos", 83 }, { "total", 214 } };
        }
    }

    static string faixa = "", capa = "", fonte = ""; static int leituras;

    delegate bool Visita(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visita v, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

    static readonly string[][] Programas = {
        new[] { "deezer", "Deezer" }, new[] { "spotify", "Spotify" }, new[] { "zunemusic", "Media Player" }, new[] { "applemusic", "Apple Music" },
        new[] { "tidal", "TIDAL" }, new[] { "vlc", "VLC" }, new[] { "youtubemusic", "YouTube Music" } };
    static readonly string[][] Navegadores = {
        new[] { "chrome", "Chrome" }, new[] { "msedge", "Edge" }, new[] { "microsoftedge", "Edge" }, new[] { "firefox", "Firefox" }, new[] { "308046b0af4a39cb", "Firefox" },
        new[] { "brave", "Brave" }, new[] { "opera", "Opera" }, new[] { "vivaldi", "Vivaldi" } };
    static readonly string[] Sites = { "YouTube Music", "YouTube", "Spotify", "Deezer", "SoundCloud", "Twitch", "Netflix" };

    // Windows only reports the browser; the site shows in the window title while its tab is in front
    static string Site(string titulo)
    {
        string achado = null;
        EnumWindows((h, l) =>
        {
            var s = new StringBuilder(512); GetWindowText(h, s, 512); string j = s.ToString();
            int i = j.IndexOf(titulo, StringComparison.OrdinalIgnoreCase); if (i < 0) return true;
            string resto = j.Substring(i + titulo.Length); // after the name, so a video called "YouTube" doesn't fool it
            foreach (var x in Sites) if (resto.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0) { achado = x; return false; }
            return true;
        }, IntPtr.Zero);
        return achado;
    }
    static string Fonte(string id, string titulo)
    {
        string i = id.ToLowerInvariant();
        foreach (var x in Navegadores) if (i.Contains(x[0])) return Site(titulo) ?? x[1];
        foreach (var x in Programas) if (i.Contains(x[0])) return x[1];
        string n = id.Split('!')[0].Split('_')[0]; if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
        return n.Substring(n.LastIndexOfAny(new[] { '.', '\\' }) + 1);
    }

    public static Dic Ler()
    {
        if (gerente == null) gerente = Listas.Esperar(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        var s = gerente.GetCurrentSession();
        var p = s == null ? null : Listas.Esperar(s.TryGetMediaPropertiesAsync());
        if (p == null || string.IsNullOrEmpty(p.Title)) { faixa = capa = ""; return null; }
        string esta = s.SourceAppUserModelId + "|" + p.Title + "|" + p.Artist;
        if (esta != faixa) { faixa = esta; capa = fonte = ""; leituras = 0; }
        if (fonte == "" || Array.Exists(Navegadores, x => x[1] == fonte)) fonte = Fonte(s.SourceAppUserModelId, p.Title);
        // the cover usually arrives a little after the title: check the first few reads, then stop spending time on it
        if (leituras < 4) { leituras++; try { capa = Capa(p.Thumbnail) ?? capa; } catch (Exception e) { Log.Escrever("cover: " + e.Message); } }
        var info = s.GetPlaybackInfo(); bool tocando = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        // programs report the position only now and then: the rest is the time elapsed since
        var linha = s.GetTimelineProperties(); double total = (linha.EndTime - linha.StartTime).TotalSeconds, pos = (linha.Position - linha.StartTime).TotalSeconds;
        double passou = (DateTimeOffset.Now - linha.LastUpdatedTime).TotalSeconds;
        if (tocando && passou > 0 && passou < 86400) pos += passou * (info.PlaybackRate ?? 1);
        if (total > 0) pos = Math.Max(0, Math.Min(total, pos));
        return new Dic { { "titulo", p.Title }, { "artista", p.Artist ?? "" }, { "capa", capa }, { "fonte", fonte }, { "tocando", tocando },
            { "pos", (int)pos }, { "total", total > 0 ? (int)total : 0 } };
    }

    // crops the center to a square and shrinks it, so the page gets only a few KB
    static string Capa(Windows.Storage.Streams.IRandomAccessStreamReference r)
    {
        if (r == null) return null;
        const int LADO = 120;
        using (var aberto = Listas.Esperar(r.OpenReadAsync())) using (var leitor = new Windows.Storage.Streams.DataReader(aberto))
        {
            uint n = Listas.Esperar<uint>(leitor.LoadAsync((uint)Math.Min(aberto.Size, 20000000UL))); if (n == 0) return null;
            var bytes = new byte[n]; leitor.ReadBytes(bytes);
            using (var m = new MemoryStream(bytes))
            using (var i = Image.FromStream(m)) using (var b = new Bitmap(LADO, LADO)) using (var g = Graphics.FromImage(b)) using (var sai = new MemoryStream())
            {
                int lado = Math.Min(i.Width, i.Height);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(i, new Rectangle(0, 0, LADO, LADO), new Rectangle((i.Width - lado) / 2, (i.Height - lado) / 2, lado, lado), GraphicsUnit.Pixel);
                b.Save(sai, System.Drawing.Imaging.ImageFormat.Jpeg);
                return Convert.ToBase64String(sai.ToArray());
            }
        }
    }
}

/* Connect or disconnect Bluetooth audio: the same request Windows sends to the audio driver, without opening a window */
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnumAudio
{
    int EnumAudioEndpoints(int fluxo, int estados, out IColecaoAudio c);
    int GetDefaultAudioEndpoint(int fluxo, int papel, out IAparelhoAudio d);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IAparelhoAudio d);
}
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IColecaoAudio { int GetCount(out int n); int Item(int i, out IAparelhoAudio d); }
[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAparelhoAudio
{
    int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    int OpenPropertyStore(int acesso, out IPropriedades p);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[StructLayout(LayoutKind.Sequential)] struct Chave { public Guid conjunto; public int id; }
[StructLayout(LayoutKind.Sequential)] struct Valor { public short tipo, r1, r2, r3; public IntPtr p, p2; }
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropriedades { int GetCount(out int n); int GetAt(int i, out Chave k); int GetValue(ref Chave k, out Valor v); }
[Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITopologia { int GetConnectorCount(out int n); int GetConnector(int i, out IConector c); }
[Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IConector
{
    int f0(); int f1(); int f2(); int f3(); int f4(); int f5(); int f6();
    int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[StructLayout(LayoutKind.Sequential)] struct KsPropriedade { public Guid conjunto; public int id, flags; }
[Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKsControl { [PreserveSig] int KsProperty(ref KsPropriedade p, int tam, IntPtr dados, int tamDados, out int devolvido); }

/* sound output: the active speakers and headphones, and switching the one Windows uses (the same call the Windows
   panel makes; the interface isn't documented but has been stable since Windows 7) */
[Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    int f0(); int f1(); int f2(); int f3(); int f4(); int f5(); int f6(); int f7(); int f8(); int f9();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int papel);
}
[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient { }

static class SaidaSom
{
    public static List<Dic> Ler()
    {
        var r = new List<Dic>();
        var e = (IEnumAudio)new MMDeviceEnumerator();
        string padrao = "";
        try { IAparelhoAudio d; if (e.GetDefaultAudioEndpoint(0, 1, out d) == 0) d.GetId(out padrao); } catch { }
        IColecaoAudio col; Marshal.ThrowExceptionForHR(e.EnumAudioEndpoints(0, 1, out col)); // speakers, only the ones active now
        int n; col.GetCount(out n);
        for (int i = 0; i < n; i++)
        {
            try
            {
                IAparelhoAudio d; col.Item(i, out d);
                string id; d.GetId(out id);
                IPropriedades p; d.OpenPropertyStore(0, out p);
                var k = new Chave { conjunto = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), id = 14 };
                Valor v; p.GetValue(ref k, out v);
                string nome = v.tipo == 31 ? Marshal.PtrToStringUni(v.p) : "";
                r.Add(new Dic { { "id", id }, { "nome", string.IsNullOrEmpty(nome) ? Idioma.T("Saída de som", "Sound output") : nome }, { "padrao", id == padrao } });
            }
            catch (Exception x) { Log.Escrever("sound output: " + x.Message); }
        }
        r.Sort((a, b) => string.Compare((string)a["nome"], (string)b["nome"]));
        return r;
    }

    // for music and videos, for the system and for calls, like the Windows panel
    public static bool Escolher(string id)
    {
        var c = (IPolicyConfig)new PolicyConfigClient();
        bool ok = true;
        for (int papel = 0; papel < 3; papel++) { int hr = c.SetDefaultEndpoint(id, papel); if (hr < 0) { ok = false; Log.Escrever("sound output: Windows answered 0x" + hr.ToString("X8")); } }
        return ok;
    }
}

static class AudioBluetooth
{
    static object Ativar(IAparelhoAudio d, Guid iid) { object o; Marshal.ThrowExceptionForHR(d.Activate(ref iid, 23, IntPtr.Zero, out o)); return o; }

    // returns how many commands the driver accepted for the device with this name
    public static int Pedir(string nome, bool conectar)
    {
        var e = (IEnumAudio)new MMDeviceEnumerator();
        IColecaoAudio col; Marshal.ThrowExceptionForHR(e.EnumAudioEndpoints(2, 0xF, out col));
        int n; col.GetCount(out n); int aceitos = 0;
        var feitos = new List<string>();
        for (int i = 0; i < n; i++)
        {
            try
            {
                IAparelhoAudio d; col.Item(i, out d);
                IPropriedades p; d.OpenPropertyStore(0, out p);
                var k = new Chave { conjunto = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), id = 14 };
                Valor v; p.GetValue(ref k, out v);
                string amigavel = v.tipo == 31 ? Marshal.PtrToStringUni(v.p) : "";
                if (amigavel == null || !(amigavel.Contains("(" + nome + ")") || amigavel.Contains("(" + nome + " "))) continue;
                var topo = (ITopologia)Ativar(d, typeof(ITopologia).GUID);
                IConector c; Marshal.ThrowExceptionForHR(topo.GetConnector(0, out c));
                string id; Marshal.ThrowExceptionForHR(c.GetDeviceIdConnectedTo(out id));
                if (feitos.Contains(id)) continue; feitos.Add(id);
                IAparelhoAudio filtro; Marshal.ThrowExceptionForHR(e.GetDevice(id, out filtro));
                var ks = (IKsControl)Ativar(filtro, typeof(IKsControl).GUID);
                var prop = new KsPropriedade { conjunto = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), id = conectar ? 0 : 1, flags = 1 };
                int r; int hr = ks.KsProperty(ref prop, Marshal.SizeOf(typeof(KsPropriedade)), IntPtr.Zero, 0, out r);
                if (hr >= 0) aceitos++; else Log.Escrever("bluetooth " + nome + ": driver answered 0x" + hr.ToString("X8"));
            }
            catch (Exception x) { Log.Escrever("bluetooth " + nome + ": " + x.Message); }
        }
        return aceitos;
    }
}

[ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IBarraTarefas { void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); }
[ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class BarraTarefas { }

/* disconnect mice, keyboards and the like: asks the Bluetooth radio itself */
static class RadioBluetooth
{
    [StructLayout(LayoutKind.Sequential)] struct Busca { public int tamanho; }
    [DllImport("bthprops.cpl")] static extern IntPtr BluetoothFindFirstRadio(ref Busca p, out IntPtr radio);
    [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr busca);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint codigo, ref ulong entrada, int tam, IntPtr saida, int tamSaida, out int devolvido, IntPtr o);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    public static bool Desconectar(string endereco)
    {
        ulong a; if (!ulong.TryParse(endereco.Replace(":", ""), System.Globalization.NumberStyles.HexNumber, null, out a)) return false;
        var p = new Busca { tamanho = 4 }; IntPtr radio; IntPtr busca = BluetoothFindFirstRadio(ref p, out radio);
        if (busca == IntPtr.Zero) return false;
        int n; bool ok = DeviceIoControl(radio, 0x41000C, ref a, 8, IntPtr.Zero, 0, out n, IntPtr.Zero);
        if (!ok) Log.Escrever("disconnect: error " + Marshal.GetLastWin32Error());
        CloseHandle(radio); BluetoothFindRadioClose(busca);
        return ok;
    }
}

/* hides the window the app has to open to click on your behalf */
static class Invisivel
{
    delegate bool Visita(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visita v, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint cor, byte alfa, uint flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint cor, out byte alfa, out uint flags);
    public static bool Esta(IntPtr h) { uint c, f; byte a; return GetLayeredWindowAttributes(h, out c, out a, out f) && a == 0; }
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int processo);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    // if the window didn't close, restore it as it was
    public static void Restaurar(IntPtr h)
    {
        Thread.Sleep(700);
        if (!IsWindow(h) || !Esta(h)) return;
        SetLayeredWindowAttributes(h, 0, 255, 2);
        SetWindowLong(h, -20, GetWindowLong(h, -20) & ~0x80000);
        try { var b = (IBarraTarefas)new BarraTarefas(); b.HrInit(); b.AddTab(h); } catch { }
    }
    static void TirarDaBarra(IntPtr h)
    {
        try { var b = (IBarraTarefas)new BarraTarefas(); b.HrInit(); b.DeleteTab(h); }
        catch (Exception e) { Log.Escrever("taskbar: " + e.Message); }
    }

    static List<IntPtr> Procurar(string classe, string titulo)
    {
        var achadas = new List<IntPtr>();
        EnumWindows((h, p) =>
        {
            var c = new StringBuilder(128); GetClassName(h, c, 128);
            if (c.ToString() != classe) return true;
            var n = new StringBuilder(128); GetWindowText(h, n, 128);
            if (n.ToString().Contains(titulo)) achadas.Add(h);
            return true;
        }, IntPtr.Zero);
        return achadas;
    }

    // version 1.0.0 could leave a background Samsung window transparent
    public static void Recuperar(string classe, string titulo)
    {
        foreach (var h in Procurar(classe, titulo))
            if (!IsWindowVisible(h) && Esta(h)) { SetLayeredWindowAttributes(h, 0, 255, 2); SetWindowLong(h, -20, GetWindowLong(h, -20) & ~0x80000); }
    }

    static volatile int geracao;
    // stops the watchers still running; a window they already hid becomes visible again
    public static void Parar() { geracao++; }

    // hides the window as soon as it shows up and gives the focus back to whoever had it; call right before opening it
    public static void Vigiar(string classe, string titulo, bool ignorarAtuais = false)
    {
        int minha = geracao;
        var outras = ignorarAtuais ? Procurar(classe, titulo) : new List<IntPtr>(); // Samsung keeps another window hidden all the time
        IntPtr foco = Nativo.GetForegroundWindow();
        var t = new Thread(() =>
        {
            var relogio = Stopwatch.StartNew(); long quando = -1; IntPtr janela = IntPtr.Zero; int dono = 0;
            while (relogio.ElapsedMilliseconds < 30000)
            {
                if (janela != IntPtr.Zero && !IsWindow(janela)) break; // already closed
                if (minha != geracao) { if (janela != IntPtr.Zero) Restaurar(janela); break; } // whoever opened it gave up
                if (quando < 0 || relogio.ElapsedMilliseconds - quando < 2000) // the taskbar button sometimes shows up later
                    foreach (var h in Procurar(classe, titulo))
                    {
                        if (outras.Contains(h)) continue;
                        SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80000);
                        SetLayeredWindowAttributes(h, 0, 0, 2);
                        TirarDaBarra(h);
                        janela = h; GetWindowThreadProcessId(h, out dono);
                        if (quando < 0 && IsWindowVisible(h)) quando = relogio.ElapsedMilliseconds;
                    }
                // whoever is typing somewhere else keeps the focus
                IntPtr frente = Nativo.GetForegroundWindow(); int deQuem = 0;
                if (frente != IntPtr.Zero) GetWindowThreadProcessId(frente, out deQuem);
                if (dono != 0 && deQuem == dono)
                {
                    if (foco != IntPtr.Zero && IsWindow(foco))
                    {
                        Nativo.keybd_event(0xFF, 0, 2, UIntPtr.Zero); // unassigned key: Windows only lets go of the focus after some input
                        Nativo.PegarFoco(foco);
                    }
                }
                else if (frente != IntPtr.Zero) foco = frente;
                Thread.Sleep(quando < 0 ? 5 : 20);
            }
        });
        t.IsBackground = true; t.Start();
    }
}

/* Night light: switched directly in the state Windows stores (without opening a window).
   The schedule is changed through Windows Settings. */
static class LuzNoturna
{
    const string CHAVE = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    // the 19th byte is 0x15 when on and 0x13 when off; anything else is an unknown format and is left alone
    static byte[] Dados()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(CHAVE))
        {
            var d = k == null ? null : k.GetValue("Data") as byte[];
            return d != null && d.Length > 30 && (d[18] == 0x13 || d[18] == 0x15) ? d : null;
        }
    }
    public static bool? Ligada() { var d = Dados(); return d == null ? (bool?)null : d[18] == 0x15; }
    static long ultimo;
    public static void Alternar() { Definir(Ligada() != true); }
    public static void Definir(bool ligar)
    {
        var d = Dados();
        if (d == null) throw new Exception(Idioma.T("o Windows guarda a Luz noturna num formato que não conheço", "Windows stores Night light in an unknown format"));
        if ((d[18] == 0x15) == ligar) return;
        var l = new List<byte>(d);
        if (ligar) { l[18] = 0x15; l.InsertRange(23, new byte[] { 0x10, 0x00 }); }
        else { l[18] = 0x13; l.RemoveRange(23, 2); }
        // Windows ignores a change whose time isn't newer than the last one: two clicks in the same second got out of step
        long agora = Math.Max((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds, ultimo + 1); ultimo = agora;
        for (int i = 0; i < 5; i++) l[10 + i] = (byte)(((agora >> (7 * i)) & 0x7F) | (i < 4 ? 0x80 : 0));
        using (var k = Registry.CurrentUser.OpenSubKey(CHAVE, true)) k.SetValue("Data", l.ToArray(), RegistryValueKind.Binary);
    }
    public static AutomationElement Janela()
    {
        foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children,
                     new PropertyCondition(AutomationElement.ClassNameProperty, "ApplicationFrameWindow")))
            if (w.Current.Name.StartsWith("Configura") || w.Current.Name == "Settings") return w;
        return null;
    }
    public static bool Programacao()
    {
        bool abri = Janela() == null;
        if (abri) Invisivel.Vigiar("ApplicationFrameWindow", Idioma.PT ? "Configura" : "Settings");
        AutomationElement w = null, b = null;
        try
        {
            Process.Start("ms-settings:nightlight");
            for (int i = 0; i < 40 && b == null; i++)
            {
                Thread.Sleep(250);
                w = Janela(); if (w == null) continue;
                b = w.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty,
                    "SystemSettings_Display_BlueLight_AutomaticOnSchedule_ToggleSwitch"));
            }
            if (b == null) throw new Exception(Idioma.T("não achei a programação da Luz noturna", "couldn't find the Night light schedule"));
            var p = (TogglePattern)b.GetCurrentPattern(TogglePattern.Pattern);
            p.Toggle(); Thread.Sleep(900);
            return p.Current.ToggleState == ToggleState.On;
        }
        finally
        {
            // closes the window it opened, even after a failure, and makes it visible again if it stays open
            if (abri && (w != null || (w = Janela()) != null))
            {
                IntPtr h = new IntPtr(w.Current.NativeWindowHandle);
                try { ((WindowPattern)w.GetCurrentPattern(WindowPattern.Pattern)).Close(); } catch { }
                Invisivel.Restaurar(h);
            }
            // the window may still be about to open: it must not stay invisible
            if (abri) Invisivel.Parar();
        }
    }
}

/* Samsung Settings, driven through its own window */
static class Samsung
{
    // key -> page, identifier, button names (English|Portuguese), since several share the same identifier
    public static readonly string[][] Chaves = {
        new[] { "facil", "Connections", "ToggleSwitch", "Easy Bluetooth connection|Conexão fácil Bluetooth" },
        new[] { "dolby", "Sound", "ToggleSwitch", "Dolby Atmos" },
        new[] { "vision", "Display", "ToggleSwitch", "Vision Booster" },
        new[] { "camera", "SecurityPrivacy", "ToggleSwitch", "Block camera|Bloquear câmera" },
        new[] { "protecao", "BatteryPerformance", "ToggleSwitch", "Battery protection|Protect battery|Proteção da bateria" },
        new[] { "usb", "BatteryPerformance", "ToggleSwitch", "USB charging|Carregamento por USB" } };
    public static readonly string[] Modos = { "FanOff", "LowNoise", "Optimize", "HighPerf" }; // position = number in the registry

    // without Samsung Settings installed, the panel hides everything that depends on it (--sem-samsung simulates that in tests)
    public static readonly bool Existe = Array.IndexOf(Environment.GetCommandLineArgs(), "--sem-samsung") < 0 && Instalado();
    static bool Instalado()
    {
        using (var k = Registry.ClassesRoot.OpenSubKey("samsungsettings15")) return k != null;
    }

    public static int ModoAtual()
    {
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Samsung\SamsungSettings\ModulePerformance"))
        {
            if (k == null) return -1;
            int v; return int.TryParse(Convert.ToString(k.GetValue("Value")), out v) ? v : -1;
        }
    }

    static AutomationElement Janela()
    {
        foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
            if (w.Current.ClassName == "WinUIDesktopWin32WindowClass" && w.Current.Name.Contains("Samsung")) return w;
        return null;
    }

    static AutomationElement Achar(AutomationElement w, string id, string nome, int tentativas = 30)
    {
        Condition c = new PropertyCondition(AutomationElement.AutomationIdProperty, id);
        if (nome != null)
        {
            var nomes = Array.ConvertAll(nome.Split('|'), x => (Condition)new PropertyCondition(AutomationElement.NameProperty, x));
            c = new AndCondition(c, nomes.Length == 1 ? nomes[0] : new OrCondition(nomes));
        }
        for (int i = 0; i < tentativas; i++)
        {
            var e = w.FindFirst(TreeScope.Descendants, c);
            if (e != null) return e;
            Thread.Sleep(200);
        }
        throw new Exception(Idioma.T("não achei '", "couldn't find '") + (nome ?? id) + Idioma.T("' no Samsung Settings", "' in Samsung Settings"));
    }

    static void Pagina(AutomationElement w, string id)
    {
        ((SelectionItemPattern)Achar(w, id, null, 100).GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); // right after the PC starts, Samsung Settings takes a while to load
        Thread.Sleep(900);
    }

    // opens it (if needed), hides it, runs the action and puts the window back as it was
    static void Usar(Action<AutomationElement> acao)
    {
        var w = Janela(); bool abri = w == null || Invisivel.Esta(new IntPtr(w.Current.NativeWindowHandle));
        if (w == null)
        {
            Invisivel.Vigiar("WinUIDesktopWin32WindowClass", "Samsung", true);
            try { Process.Start("samsungsettings15:-Go-PerformanceMode"); } catch { Invisivel.Parar(); throw; }
            for (int i = 0; i < 72 && w == null; i++) { Thread.Sleep(250); w = Janela(); }
            // gave up: the window may still be about to open, and it must not stay invisible
            if (w == null) { Invisivel.Parar(); throw new Exception(Idioma.T("o Samsung Settings não abriu", "Samsung Settings didn't open")); }
            Thread.Sleep(1200);
        }
        try
        {
            if (abri) Log.Escrever("Samsung window hidden: " + Invisivel.Esta(new IntPtr(w.Current.NativeWindowHandle)));
            acao(w);
        }
        finally
        {
            if (abri) Fechar(w);
        }
    }

    // if the app was closed halfway through an action, closes the window left hidden
    public static void Limpar()
    {
        Invisivel.Recuperar("WinUIDesktopWin32WindowClass", "Samsung");
        var w = Janela();
        if (w != null && Invisivel.Esta(new IntPtr(w.Current.NativeWindowHandle))) Fechar(w);
    }

    static void Fechar(AutomationElement w)
    {
        IntPtr h = new IntPtr(w.Current.NativeWindowHandle);
        try { ((WindowPattern)w.GetCurrentPattern(WindowPattern.Pattern)).Close(); } catch { }
        Invisivel.Restaurar(h);
    }

    static bool Ligado(AutomationElement e) { return ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On; }
    static void Escolher(AutomationElement e) { ((SelectionItemPattern)e.GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); }
    static bool Escolhido(AutomationElement e) { return ((SelectionItemPattern)e.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected; }

    public static void MudarModo(int modo)
    {
        Usar(w => { Pagina(w, "BatteryPerformance"); 
            Escolher(Achar(w, Modos[modo], null));
            for (int i = 0; i < 30 && ModoAtual() != modo; i++) Thread.Sleep(100); // only as long as Samsung takes
            Thread.Sleep(300);
        });
        if (ModoAtual() != modo) throw new Exception(Idioma.T("o modo não mudou", "the mode didn't change"));
    }

    public static void Alternar(string chave, Dictionary<string, bool> estado)
    {
        foreach (var c in Chaves)
        {
            if (c[0] != chave) continue;
            string[] x = c;
            Usar(w =>
            {
                Pagina(w, x[1]);
                var e = Achar(w, x[2], x[3]);
                ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
                Thread.Sleep(1200);
                estado[x[0]] = Ligado(Achar(w, x[2], x[3]));
            });
        }
    }

    public static void Hdr(bool claro, Dictionary<string, bool> estado)
    {
        Usar(w =>
        {
            Pagina(w, "Display");
            Escolher(Achar(w, claro ? "RadioBrightness" : "RadioNormal", null));
            Thread.Sleep(1000);
            estado["hdr"] = claro;
        });
    }

    public static void Ler(Dictionary<string, bool> estado, List<string> falhas)
    {
        Usar(w =>
        {
            string pagina = null;
            foreach (var c in Chaves)
            {
                try
                {
                    if (pagina != c[1]) { Pagina(w, c[1]); pagina = c[1]; }
                    estado[c[0]] = Ligado(Achar(w, c[2], c[3]));
                }
                catch (Exception e) { falhas.Add(c[0] + ": " + e.Message); }
            }
            try { Pagina(w, "Display"); estado["hdr"] = Escolhido(Achar(w, "RadioBrightness", null)); }
            catch (Exception e) { falhas.Add("hdr: " + e.Message); }
        });
    }
}

/* Bluetooth device battery and last connection from Windows device properties */
static class DadosBluetooth
{
    public sealed class Dispositivo
    {
        public int? Bateria;
        public DateTime? BateriaLida, UltimaConexao;
        public DateTime? VistoEm
        {
            get { return !UltimaConexao.HasValue || BateriaLida > UltimaConexao ? BateriaLida : UltimaConexao; }
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct Info { public int tamanho; public Guid classe; public int inst; public IntPtr r; }
    [StructLayout(LayoutKind.Sequential)] struct ChaveProp { public Guid conjunto; public int id; }
    static readonly Guid PropriedadesBateria = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
    static readonly ChaveProp Nivel = new ChaveProp { conjunto = PropriedadesBateria, id = 2 };
    static readonly ChaveProp LeituraBateria = new ChaveProp { conjunto = PropriedadesBateria, id = 7 };
    static readonly ChaveProp UltimaConexao = new ChaveProp { conjunto = new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), id = 11 };
    const int TipoByte = 3, TipoFileTime = 16;
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(IntPtr classe, string enumerador, IntPtr janela, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr lista, int i, ref Info d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceRegistryProperty(IntPtr lista, ref Info d, int prop, out int tipo, byte[] buf, int tam, out int preciso);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW")] static extern bool SetupDiGetDeviceProperty(IntPtr lista, ref Info d, ref ChaveProp k, out int tipo, byte[] buf, int tam, out int preciso, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr lista);

    static byte[] Prop(IntPtr lista, ref Info d, ChaveProp chave, int tipoEsperado, int tamanho)
    {
        var b = new byte[tamanho]; int tipo, n;
        return SetupDiGetDeviceProperty(lista, ref d, ref chave, out tipo, b, b.Length, out n, 0) && tipo == tipoEsperado && n == tamanho ? b : null;
    }

    static DateTime? LerHora(IntPtr lista, ref Info d, ChaveProp chave, long agora)
    {
        var data = Prop(lista, ref d, chave, TipoFileTime, sizeof(long));
        if (data == null) return null;
        long instante = BitConverter.ToInt64(data, 0);
        return instante > 0 && instante <= agora ? DateTime.FromFileTimeUtc(instante) : (DateTime?)null;
    }

    public static Dictionary<string, Dispositivo> Ler()
    {
        var r = new Dictionary<string, Dispositivo>();
        long agora = DateTime.UtcNow.ToFileTimeUtc();
        foreach (var enumerador in new[] { "BTHENUM", "BTHLE" })
        {
            IntPtr lista = SetupDiGetClassDevs(IntPtr.Zero, enumerador, IntPtr.Zero, 4);
            if (lista == new IntPtr(-1)) continue;
            try
            {
                var d = new Info(); d.tamanho = Marshal.SizeOf(typeof(Info));
                for (int i = 0; SetupDiEnumDeviceInfo(lista, i, ref d); i++)
                {
                    var nivel = Prop(lista, ref d, Nivel, TipoByte, sizeof(byte));
                    bool temBateria = nivel != null && nivel[0] <= 100;
                    var conexao = LerHora(lista, ref d, UltimaConexao, agora);
                    if (!temBateria && !conexao.HasValue) continue;
                    var nome = new byte[512]; int tipo, n;
                    if (!SetupDiGetDeviceRegistryProperty(lista, ref d, 12, out tipo, nome, nome.Length, out n)) continue;
                    string s = Encoding.Unicode.GetString(nome, 0, Math.Max(0, n - 2)).TrimEnd('\0').Replace(" Hands-Free AG", "");
                    Dispositivo atual;
                    if (!r.TryGetValue(s, out atual)) r[s] = atual = new Dispositivo();
                    if (conexao.HasValue && (!atual.UltimaConexao.HasValue || conexao > atual.UltimaConexao)) atual.UltimaConexao = conexao;
                    if (temBateria)
                    {
                        atual.Bateria = nivel[0];
                        atual.BateriaLida = LerHora(lista, ref d, LeituraBateria, agora);
                    }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(lista); }
        }
        return r;
    }
}

/* redirect: clicking the Wi-Fi, volume and battery icons opens our panel (Shift or Alt + click opens the Windows one) */
static class Desvio
{
    delegate IntPtr Gancho(int codigo, IntPtr msg, IntPtr dados);
    [StructLayout(LayoutKind.Sequential)] struct Ponto { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct Mouse { public Ponto pt; public int dado, flags, tempo; public IntPtr extra; }
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int tipo, Gancho g, IntPtr modulo, int thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int codigo, IntPtr msg, IntPtr dados);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string nome);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Ponto p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int tecla);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string classe, string titulo);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    static IntPtr instalado;
    public static volatile bool Ligado;
    public static Rectangle Area;
    public static Action AoClicar;
    public static int Engolidos; // clicks taken from the taskbar (tests)
    static Gancho gancho; static bool engolirSoltura;
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Ponto p);
    static volatile int ultimoEvento = Environment.TickCount, localizadoEm; static volatile bool reinstalar;
    static readonly AutoResetEvent localizarJa = new AutoResetEvent(false);
    static Rectangle barra; // taskbar bounds, to notice the mouse arriving there
    static readonly System.Collections.Concurrent.ConcurrentQueue<string> notas = new System.Collections.Concurrent.ConcurrentQueue<string>();
    static void Anotar(string n) { if (notas.Count < 20) notas.Enqueue(n); localizarJa.Set(); }

    public static void Iniciar()
    {
        // own thread: the mouse doesn't stutter if the panel is busy
        var t = new Thread(() =>
        {
            gancho = Ver;
            Action instalar = () =>
            {
                // the new hook goes in before the old one leaves, so no click slips through in between
                IntPtr novo = SetWindowsHookEx(14, gancho, GetModuleHandle(null), 0);
                if (novo == IntPtr.Zero) { Log.Escrever("redirect: could not watch the mouse"); return; }
                if (instalado != IntPtr.Zero) UnhookWindowsHookEx(instalado);
                instalado = novo; ultimoEvento = Environment.TickCount;
            };
            instalar();
            // Windows silently drops the hook when the system stalls (sleep, lock, heavy load): reinstall it
            // right away when the mouse moves and the hook hears nothing, and every second anyway
            int ciclos = 0;
            var renovar = new Timer(); renovar.Interval = 500; renovar.Tick += (s, e) =>
            {
                if (engolirSoltura) return;
                if (reinstalar) { reinstalar = false; Log.Escrever("redirect: hook was dropped, reinstalled"); instalar(); ciclos = 0; }
                else if (++ciclos >= 2) { instalar(); ciclos = 0; } // every second: a hook Windows dropped while the mouse stood still comes back before the next click
            };
            renovar.Start();
            Application.Run();
        });
        t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Priority = ThreadPriority.Highest; t.Start();
        // the icons move around, so their position is checked periodically
        // and again as soon as the mouse reaches the taskbar, so the first click already finds them
        var a = new Thread(() =>
        {
            Ponto antes; GetCursorPos(out antes);
            while (true)
            {
                bool pedido = localizarJa.WaitOne(1000);
                string nota; while (notas.TryDequeue(out nota)) Log.Escrever("redirect: " + nota);
                if (!Ligado) continue;
                Ponto agora; GetCursorPos(out agora);
                if ((agora.x != antes.x || agora.y != antes.y) && Environment.TickCount - ultimoEvento > 1500) reinstalar = true;
                antes = agora;
                if (pedido || Environment.TickCount - localizadoEm > 1500) { Localizar(); localizadoEm = Environment.TickCount; }
            }
        });
        a.IsBackground = true; a.Start();
    }

    public class Peca { public string Classe, Nome; public Rectangle R; public override string ToString() { return Classe.Replace("SystemTray.", "") + "@" + R.X + "+" + R.Width; } }
    static readonly string[] GRUPO = { "SystemTray.AccentButton", "SystemTray.OmniButtonLeft", "SystemTray.OmniButtonCenter", "SystemTray.OmniButtonRight" };
    static int lidoEm = Environment.TickCount;

    // every SystemTray piece of the taskbar, left to right; null when the taskbar can't be read
    public static List<Peca> LerPecas()
    {
        IntPtr janela = FindWindow("Shell_TrayWnd", null);
        if (janela == IntPtr.Zero) return null; // explorer restarting
        var elemento = AutomationElement.FromHandle(janela);
        var b = elemento.Current.BoundingRectangle;
        if (!b.IsEmpty) barra = new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height);
        // only the classes that matter (a handful of pieces): asking every element of the taskbar means hundreds of calls into Explorer
        var classes = new[] { "SystemTray.AccentButton", "SystemTray.AccentText", "SystemTray.OmniButton", "SystemTray.OmniButtonLeft", "SystemTray.OmniButtonCenter", "SystemTray.OmniButtonRight" };
        var condicoes = new Condition[classes.Length];
        for (int i = 0; i < classes.Length; i++) condicoes[i] = new PropertyCondition(AutomationElement.ClassNameProperty, classes[i]);
        var pecas = new List<Peca>();
        foreach (AutomationElement e in elemento.FindAll(TreeScope.Descendants, new OrCondition(condicoes)))
        {
            var r = e.Current.BoundingRectangle; if (r.IsEmpty) continue;
            pecas.Add(new Peca { Classe = e.Current.ClassName ?? "", Nome = e.Current.Name ?? "", R = new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height) });
        }
        pecas.Sort((x, y) => x.R.X.CompareTo(y.R.X));
        return pecas;
    }

    /* the area of the quick settings icons (network, volume, battery): the button pieces left of the clock. Windows names
       the pieces by their place in a group (three icons: Accent, OmniCenter, Accent; two on a desktop: Accent, OmniRight),
       and the clock may be OmniButton (alone) or OmniButtonLeft (with the bell), so the clock is found by the time in its name.
       The microphone notice (AccentText) never counts. Empty when the clock isn't found */
    public static Rectangle CalcularArea(List<Peca> pecas, DateTime agora)
    {
        var horas = new List<string>();
        foreach (var t in new[] { agora, agora.AddMinutes(-1) })
            foreach (var f in new[] { "H:mm", "HH:mm", "h:mm", "t" }) horas.Add(t.ToString(f));
        var relogio = pecas.Find(x => (x.Classe == "SystemTray.OmniButton" || x.Classe == "SystemTray.OmniButtonLeft") && horas.Exists(h => x.Nome.Contains(h)));
        if (relogio == null) return Rectangle.Empty;
        var area = Rectangle.Empty;
        foreach (var x in pecas)
            if (x != relogio && x.R.Right <= relogio.R.X && Array.IndexOf(GRUPO, x.Classe) >= 0)
                area = area.IsEmpty ? x.R : Rectangle.Union(area, x.R);
        return area;
    }

    public static void Localizar()
    {
        try
        {
            var pecas = LerPecas();
            if (pecas == null)
            {
                // the taskbar couldn't be read: the old place is kept only for a few seconds, then nothing is redirected
                if (Environment.TickCount - lidoEm > 10000 && !Area.IsEmpty) { Area = Rectangle.Empty; Log.Escrever("redirect: taskbar not readable, redirect paused"); }
                return;
            }
            lidoEm = Environment.TickCount;
            var area = CalcularArea(pecas, DateTime.Now);
            if (area != Area) Log.Escrever("redirect: icons at " + area + (area.IsEmpty ? ", clock not found among " + string.Join(" ", pecas) : ""));
            Area = area; // empty means: let every click through, never guess an old place
        }
        catch (Exception e) { Log.Escrever("redirect: " + e.Message); }
    }

    static IntPtr Ver(int codigo, IntPtr msg, IntPtr dados)
    {
        if (codigo >= 0)
        {
            int m = msg.ToInt32();
            ultimoEvento = Environment.TickCount;
            if (m == 0x200 && Ligado && Environment.TickCount - localizadoEm > 400)
            {
                var p = (Mouse)Marshal.PtrToStructure(dados, typeof(Mouse));
                if (barra.Contains(p.pt.x, p.pt.y)) { localizadoEm = Environment.TickCount; localizarJa.Set(); } // reaching the taskbar: check the icons now
            }
            if (m == 0x202 && engolirSoltura) { engolirSoltura = false; return new IntPtr(1); }
            if (m == 0x201 && Ligado)
            {
                var d = (Mouse)Marshal.PtrToStructure(dados, typeof(Mouse));
                // Windows lets a click through when the hook answers late: that is noted, to find out why on another PC
                int atraso = Environment.TickCount - d.tempo;
                if (atraso > 250 && barra.Contains(d.pt.x, d.pt.y)) Anotar("click on the taskbar reached the hook " + atraso + " ms late");
                if (Area.Contains(d.pt.x, d.pt.y) && GetAsyncKeyState(0x10) >= 0 && GetAsyncKeyState(0x12) >= 0) // Shift or Alt lets the click through
                {
                    var c = new StringBuilder(64); GetClassName(Nativo.GetAncestor(WindowFromPoint(d.pt), 2), c, 64);
                    if (c.ToString() == "Shell_TrayWnd") // only when the taskbar is really visible there
                    {
                        engolirSoltura = true; Engolidos++;
                        if (AoClicar != null) AoClicar();
                        return new IntPtr(1);
                    }
                    Anotar("click on the icons let through: the window there is " + c);
                }
                else if (!Area.IsEmpty && Rectangle.Inflate(Area, 60, 0).Contains(d.pt.x, d.pt.y) && barra.Contains(d.pt.x, d.pt.y))
                    Anotar("click next to the icons let through: " + d.pt.x + "," + d.pt.y + " outside " + Area);
            }
        }
        return CallNextHookEx(IntPtr.Zero, codigo, msg, dados);
    }
}

/* network usage: sum of the adapters with a way out to the internet */
static class Rede
{
    static long antesD, antesU; static DateTime quando = DateTime.MinValue;
    public static Dic Medir()
    {
        long d = 0, u = 0;
        foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
            var e = n.GetIPStatistics(); d += e.BytesReceived; u += e.BytesSent;
        }
        double s = (DateTime.UtcNow - quando).TotalSeconds; bool vale = s > 0 && s < 5;
        var r = new Dic { { "d", vale ? Math.Max(0, (d - antesD) * 8 / s) : 0 }, { "u", vale ? Math.Max(0, (u - antesU) * 8 / s) : 0 }, { "td", d }, { "tu", u } };
        antesD = d; antesU = u; quando = DateTime.UtcNow;
        return r;
    }
}

class Painel : Form
{
    const string TEMA_WIN = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string SUB_VIDEO = "7516b95f-f776-4464-8c53-06167f40cc99", VIDEOIDLE = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e";
    const string SUB_SLEEP = "238c9fa8-0aad-41ed-83f4-97be242c8f20", STANDBY = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", HIBER = "9d7815a6-7ee4-497e-8888-515a05f02364";

    readonly WebView2 web = new WebView2();
    readonly NotifyIcon bandeja = new NotifyIcon();
    readonly Timer relogio = new Timer();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Dictionary<string, bool> samsung = new Dictionary<string, bool>();
    readonly string arquivo = Path.Combine(Log.Pasta, "config.json");
    readonly string teste;
    Dic config;
    readonly Queue<Action> fila = new Queue<Action>();
    readonly Timer contagem = new Timer();
    readonly Timer medidor = new Timer();
    // Night light: quick clicks only set the wish; it's applied at most once every 1.2 s, and the last click wins
    readonly Timer noiteEspera = new Timer(); bool? noiteQuer; DateTime noiteEm = DateTime.MinValue;
    void AplicarNoite()
    {
        if (noiteQuer == null) return;
        double falta = 1200 - (DateTime.Now - noiteEm).TotalMilliseconds;
        if (falta > 0) { noiteEspera.Stop(); noiteEspera.Interval = (int)falta + 1; noiteEspera.Start(); Enviar(); return; }
        noiteEspera.Stop();
        bool quer = noiteQuer.Value; noiteQuer = null;
        try { if (LuzNoturna.Ligada() != quer) { LuzNoturna.Definir(quer); noiteEm = DateTime.Now; } }
        catch (Exception e) { Log.Escrever("night light: " + e.Message); aviso = e.Message; }
        Enviar();
    }
    // Airplane mode: switched off the window's thread; quick clicks only set the wish, and the last click wins
    bool? aviaoQuer, aviaoVisto; bool aviaoIndo; string erroAviao = "";
    void AlternarAviao()
    {
        bool? agora = aviaoQuer ?? ModoAviao.Ligado();
        if (agora == null) { ErroAviao("state not read"); Enviar(); return; } // never guesses: it could turn on what the person wants off
        erroAviao = ""; aviaoQuer = !agora; AplicarAviao();
    }
    void ErroAviao(string detalhe) { Log.Escrever("airplane mode: " + detalhe); erroAviao = Idioma.T("Modo avião: sem resposta", "Airplane mode: no answer"); }
    void AplicarAviao()
    {
        Enviar(); // the button changes right away
        if (aviaoIndo) return;
        aviaoIndo = true; bool quer = aviaoQuer.Value;
        System.Threading.Tasks.Task.Run(() =>
        {
            string erro = "";
            try { ModoAviao.Definir(quer); } catch (Exception e) { erro = e.Message; }
            BeginInvoke((Action)(() =>
            {
                aviaoIndo = false;
                if (aviaoQuer != quer) { AplicarAviao(); return; } // clicked again meanwhile: the last click counts, even after a failure
                aviaoQuer = null; if (erro != "") ErroAviao(erro); else aviaoVisto = quer;
                Enviar();
            }));
            foreach (int ms in new[] { 1000, 3000 }) { Thread.Sleep(ms); BeginInvoke((Action)Enviar); } // the radios take a moment to follow
        });
    }
    DateTime desligarEm = DateTime.MinValue; bool avisou;
    public volatile bool AbrirAoIniciar;
    int modo = -2, indo = -1; bool naTomada; // indo: Samsung mode being switched on (-1 = none)
    volatile bool pronto; bool ocupado; string aviso = ""; DateTime escondidoEm = DateTime.MinValue;

    public Painel(string teste)
    {
        this.teste = teste;
        Text = "WinQuickPanel";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; Location = new Point(-4000, -4000);
        ClientSize = new Size(Escala(720), Escala(560));
        BackColor = Color.FromArgb(44, 44, 44);
        web.Dock = DockStyle.Fill; Controls.Add(web);
        CarregarConfig();
        // the window and the page start with the theme background, so an opening before the page paints shows no other color
        try { if (config.ContainsKey("fundo")) { BackColor = ColorTranslator.FromHtml((string)config["fundo"]); web.DefaultBackgroundColor = BackColor; } } catch { }
        abrirAoLigar = !Ligada("minimizado"); // before anything writes the startup entry
        if (config.ContainsKey("samsung")) foreach (var p in D(config["samsung"])) samsung[p.Key] = Convert.ToBoolean(p.Value);

        var menu = new ContextMenuStrip();
        menu.Items.Add(Idioma.T("Abrir", "Open"), null, (s, e) => Mostrar());
        var iniciar = new ToolStripMenuItem(Idioma.T("Iniciar com o Windows", "Start with Windows"));
        iniciar.Click += (s, e) => { IniciarComWindows(!iniciar.Checked); };
        menu.Items.Add(iniciar);
        menu.Items.Add(Idioma.T("Restaurar meus tempos originais", "Restore my original timeouts"), null, (s, e) => Restaurar());
        menu.Items.Add(Idioma.T("Sair", "Exit"), null, (s, e) =>
        {
            for (int i = 0; (ocupado || aviaoIndo) && i < 100; i++) { Application.DoEvents(); Thread.Sleep(100); }
            bandeja.Visible = false; Application.Exit();
        });
        menu.Opening += (s, e) => { using (var k = Registry.CurrentUser.OpenSubKey(RUN)) iniciar.Checked = k != null && k.GetValue("WinQuickPanel") != null; };
        bandeja.ContextMenuStrip = menu; bandeja.Text = "WinQuickPanel"; bandeja.Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico"), SystemInformation.SmallIconSize); bandeja.Visible = teste == null;
        bandeja.MouseClick += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if ((DateTime.Now - escondidoEm).TotalMilliseconds > 350) Mostrar();
        };
        relogio.Interval = 2000; relogio.Tick += (s, e) => Vigiar();
        contagem.Interval = 1000; contagem.Tick += (s, e) => Contar();
        noiteEspera.Tick += (s, e) => AplicarNoite();
        esperaAbrir.Tick += (s, e) => { if (indoAbrir) { Log.Escrever("open: the page didn't answer in 300 ms, showing anyway"); MostrarAgora(); } };
        medidor.Interval = 1000; medidor.Tick += (s, e) =>
        {
            if (!pronto || !Visible) return; // only measures while the panel is open
            LerMusica();
            if (++segundos % 5 == 0) { Telas.Ler(); LerIA(); } // a monitor's own buttons may have changed its brightness
            try { web.CoreWebView2.PostWebMessageAsJson(json.Serialize(new Dic { { "rede", Rede.Medir() } })); }
            catch (Exception x) { Log.Escrever("network: " + x.Message); }
        };
        Deactivate += (s, e) =>
        {
            var t = new Timer(); t.Interval = 150;
            t.Tick += (a, b) =>
            {
                t.Stop(); t.Dispose();
                IntPtr f = Nativo.GetForegroundWindow();
                if (f != Handle && Nativo.GetAncestor(f, 3) != Handle && !ocupado) Esconder();
            };
            t.Start();
        };
        Shown += async (s, e) =>
        {
            try
            {
                var amb = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Log.Pasta, "webview"));
                await web.EnsureCoreWebView2Async(amb);
                web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                web.CoreWebView2.WebMessageReceived += (a, m) => Receber(m.TryGetWebMessageAsString());
                web.CoreWebView2.NavigationStarting += (a, n) => { if (n.Uri.StartsWith("http")) n.Cancel = true; };
                using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("panel.html"), Encoding.UTF8))
                    web.NavigateToString(r.ReadToEnd().Replace("<html lang=\"en\">", Idioma.PT ? "<html lang=\"pt-BR\">" : "<html lang=\"en\">"));
                if (teste == null)
                {
                    Hide();
                    string desinstalado = Path.Combine(Log.Pasta, "uninstalled");
                    if (!config.ContainsKey("iniciou") || File.Exists(desinstalado)) { IniciarComWindows(true); config["iniciou"] = true; Salvar(); }
                    try { File.Delete(desinstalado); } catch { }
                    // the copy running now is the one Windows starts: after an update to another folder, the new one takes over
                    if (IniciaComWindows) IniciarComWindows(true);
                    // a shutdown timer that was counting when the program closed (an update, for example)
                    DateTime hora;
                    if (config.ContainsKey("desligar") && DateTime.TryParse(Convert.ToString(config["desligar"]), null, System.Globalization.DateTimeStyles.RoundtripKind, out hora) && hora > DateTime.Now.AddSeconds(5))
                        LigarTimer((int)(hora - DateTime.Now).TotalSeconds);
                    else if (config.Remove("desligar")) Salvar();
                }
                SystemEvents.SessionSwitch += (a, b) =>
                {
                    if (b.Reason == SessionSwitchReason.SessionLock) bloqueado = true;
                    else if (b.Reason == SessionSwitchReason.SessionUnlock) bloqueado = false;
                };
                relogio.Start(); medidor.Start(); Vigiar();
                Atualizacao.Sozinho = () => (bool)Invoke((Func<bool>)(() => Ligada("autoAtualizar") && !Visible && !ocupado));
                if (teste == null) Atualizacao.Iniciar(() => BeginInvoke((Action)Enviar));
                Desvio.AoClicar = () => BeginInvoke((Action)(() => { if (Visible) Esconder(); else Mostrar(); }));
                Desvio.Ligado = teste == null && ComDesvio;
                Telas.Iniciar(() => BeginInvoke((Action)Enviar));
                Desvio.Iniciar();
                if (Samsung.Existe) System.Threading.Tasks.Task.Run(() => { try { Samsung.Limpar(); } catch (Exception x) { Log.Escrever("cleanup: " + x.Message); } });
                if (teste == null && Samsung.Existe && samsung.Count == 0) LerSamsung();
            }
            catch (Exception x) { Log.Escrever("startup: " + x); MessageBox.Show(x.Message, "WinQuickPanel"); Application.Exit(); }
        };
    }

    public void AbrirPeloAtalho()
    {
        if (!pronto) { AbrirAoIniciar = true; if (!pronto) return; AbrirAoIniciar = false; } // still starting: opens as soon as the interface is ready
        BeginInvoke((Action)(() => { if (Visible) return; Mostrar(); }));
    }

    int Escala(int px) { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return (int)(px * g.DpiX / 96f); }

    // new height and new position in a single step: resizing first and moving afterwards made the window jump down and back up
    void MudarAltura(int cliente)
    {
        int h = Height + cliente - ClientSize.Height;
        if (h == Height) return;
        if (!Visible || teste != null) { ClientSize = new Size(ClientSize.Width, cliente); return; }
        var a = Screen.PrimaryScreen.WorkingArea;
        SetBounds(a.Right - Width - Escala(12), a.Bottom - h - Escala(12), Width, h);
    }
    void Posicionar()
    {
        var a = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(a.Right - Width - Escala(12), a.Bottom - Height - Escala(12));
    }
    bool animando;

    // moves the window frame by frame, in step with the display, passing behind the taskbar
    void Deslizar(int de, int ate, int ms, bool freando)
    {
        IntPtr barra = Nativo.FindWindow("Shell_TrayWnd", null);
        var t = Stopwatch.StartNew(); double x = 0;
        while (x < 1)
        {
            x = Math.Min(1, t.Elapsed.TotalMilliseconds / ms);
            double r = freando ? 1 - Math.Pow(1 - x, 4) : x * x * x;
            Nativo.SetWindowPos(Handle, barra, Left, de + (int)Math.Round((ate - de) * r), 0, 0, 0x0011); // without resizing or stealing focus
            Nativo.DwmFlush();
        }
    }
    int ForaDaTela { get { return Screen.PrimaryScreen.Bounds.Bottom; } }

    int segundos;
    // rounded corners from the start: set only when showing, the very first opening of the day showed square corners for a moment
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int redondo = 2; Nativo.DwmSetWindowAttribute(Handle, 33, ref redondo, 4); }

    /* opening: the page first gets the fresh state, redraws and says its height; only then the window shows, already at its
       final size. Showing first and redrawing after made the window jump on the first opening of the day (a song started, a
       page left open, a new version) */
    bool indoAbrir; readonly Timer esperaAbrir = new Timer();
    void LerIA() { if (LigadaIA) ConsumoIA.Ler(() => BeginInvoke((Action)Enviar)); }
    void Mostrar()
    {
        Telas.Ler(); LerIA();
        if (teste == null) Atualizacao.AoAbrir(() => BeginInvoke((Action)Enviar));
        if (animando || indoAbrir || Visible) return;
        if (!pronto || teste != null) { MostrarAgora(); return; }
        indoAbrir = true;
        Enviar(); web.CoreWebView2.PostWebMessageAsJson("{\"abrir\":true}");
        esperaAbrir.Interval = 300; esperaAbrir.Stop(); esperaAbrir.Start(); // the page answers in a few ms; if not, shows anyway
    }
    void MostrarAgora()
    {
        esperaAbrir.Stop(); indoAbrir = false;
        if (animando || Visible) return; animando = true;
        Posicionar(); int fim = Top; Top = ForaDaTela;
        Show(); Activate(); Nativo.PegarFoco(Handle); web.Focus();
        Deslizar(ForaDaTela, fim, 300, true);
        TopMost = true; animando = false; LerMusica();
    }

    void Esconder()
    {
        if (!Visible || animando) return; animando = true;
        Deslizar(Top, ForaDaTela, 170, false);
        Hide(); animando = false; escondidoEm = DateTime.Now; erroAviao = ""; // already seen
    }

    int lendoMusica;
    void LerMusica(int esperaMs = 0)
    {
        if (Interlocked.Exchange(ref lendoMusica, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { Thread.Sleep(esperaMs); Post(new Dic { { "musica", Array.IndexOf(Environment.GetCommandLineArgs(), "--demo") > 0 ? Musica.Exemplo() : Musica.Ler() } }); }
            catch (Exception e) { Log.Escrever("music: " + e.Message); }
            finally { lendoMusica = 0; }
        });
    }

    void Post(object o)
    {
        string s = new JavaScriptSerializer().Serialize(o);
        BeginInvoke((Action)(() => web.CoreWebView2.PostWebMessageAsJson(s)));
    }

    // asks to connect (or disconnect) and follows until Windows confirms
    void ConectarBluetooth(string nome, bool conectar)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            string erro = "";
            try
            {
                var atual = Listas.Bluetooth().Find(i => (string)i["nome"] == nome);
                if (atual != null && (bool)atual["ligado"] == conectar) { } // already as asked
                else if (atual != null && !(bool)atual["audio"])
                {
                    if (conectar) erro = nome + Idioma.T(" conecta sozinho quando você liga e usa", " connects by itself when you turn it on and use it");
                    else if (!RadioBluetooth.Desconectar((string)atual["end"])) erro = Idioma.T("O Windows não deixou desconectar ", "Windows didn't allow disconnecting ") + nome;
                }
                else if (AudioBluetooth.Pedir(nome, conectar) == 0) erro = Idioma.T("O Windows não aceitou o pedido para ", "Windows didn't accept the request for ") + nome;
                for (int n = 0; erro == "" && n < 12 && !(atual != null && (bool)atual["ligado"] == conectar); n++)
                {
                    Thread.Sleep(1000);
                    var agora = Listas.Bluetooth().Find(i => (string)i["nome"] == nome);
                    if (agora != null && (bool)agora["ligado"] == conectar) break;
                    if (n == 11) erro = conectar ? nome + Idioma.T(" não respondeu. Está ligado e por perto?", " didn't respond. Is it on and nearby?") : nome + Idioma.T(" continua conectado", " is still connected");
                }
                Post(new Dic { { "lista", "bt" }, { "itens", Listas.Bluetooth() }, { "fim", true }, { "erro", erro }, { "nome", nome } });
            }
            catch (Exception e) { Log.Escrever("connect " + nome + ": " + e); Post(new Dic { { "lista", "bt" }, { "itens", new List<Dic>() }, { "fim", true }, { "erro", e.Message }, { "nome", nome } }); }
        });
    }

    void ConectarWifi(string nome, string senha, bool ligar)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            string erro = "";
            try { erro = Listas.ConectarWifi(nome, senha, ligar); }
            catch (Exception e) { Log.Escrever("wifi: " + e.Message); erro = e.Message; }
            Post(new Dic { { "lista", "wifi" }, { "itens", Listas.Wifi() }, { "fim", true }, { "erro", erro }, { "nome", nome } });
            // asks Windows for a fresh search, so the list fills again with real signals
            try { Listas.ProcurarRedes(); Thread.Sleep(4000); Post(new Dic { { "lista", "wifi" }, { "itens", Listas.Wifi() } }); } catch { }
        });
    }
    void RemoverBluetooth(string nome, string endereco)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            string erro = "";
            try { erro = Listas.RemoverBluetooth(nome, endereco); }
            catch (Exception e) { Log.Escrever("bluetooth: " + e.Message); erro = e.Message; }
            Post(new Dic { { "lista", "bt" }, { "itens", Listas.Bluetooth() }, { "fim", true }, { "erro", erro }, { "nome", nome } });
        });
    }
    void EsquecerWifi(string nome)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            string erro = "";
            try { erro = Listas.EsquecerWifi(nome); }
            catch (Exception e) { Log.Escrever("wifi: " + e.Message); erro = e.Message; }
            Post(new Dic { { "lista", "wifi" }, { "itens", Listas.Wifi() }, { "fim", true }, { "erro", erro }, { "nome", nome } });
        });
    }

    // fetches the list in the background so the panel doesn't freeze
    void EnviarLista(string qual, int esperaMs = 0)
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            Thread.Sleep(esperaMs);
            try
            {
                Action mandar = () =>
                {
                    // --demo (pictures for the README): made-up programs and outputs instead of the ones on this PC
                    bool demo = Array.IndexOf(Environment.GetCommandLineArgs(), "--demo") > 0 && qual == "som";
                    var itens = demo ? new List<Dic> {
                            new Dic { { "id", "a" }, { "nome", Idioma.T("Sons do sistema", "System sounds") }, { "vol", 100 }, { "mudo", false }, { "icone", "" }, { "tocando", false } },
                            new Dic { { "id", "b" }, { "nome", Idioma.T("Música", "Music") }, { "vol", 80 }, { "mudo", false }, { "icone", "" }, { "tocando", true } },
                            new Dic { { "id", "c" }, { "nome", Idioma.T("Navegador", "Browser") }, { "vol", 65 }, { "mudo", false }, { "icone", "" }, { "tocando", false } },
                            new Dic { { "id", "d" }, { "nome", Idioma.T("Chamada de vídeo", "Video call") }, { "vol", 100 }, { "mudo", true }, { "icone", "" }, { "tocando", false } } }
                        : qual == "som" ? Misturador.Ler() : qual == "wifi" ? Listas.Wifi() : Listas.Bluetooth();
                    var dados = new Dic { { "lista", qual }, { "itens", itens } };
                    if (demo) dados["saidas"] = new List<Dic> {
                            new Dic { { "id", "1" }, { "nome", Idioma.T("Alto-falantes", "Speakers") }, { "padrao", true } },
                            new Dic { { "id", "2" }, { "nome", Idioma.T("Fones de ouvido (Bluetooth)", "Headphones (Bluetooth)") }, { "padrao", false } },
                            new Dic { { "id", "3" }, { "nome", "Monitor (HDMI)" }, { "padrao", false } } };
                    else if (qual == "som") try { dados["saidas"] = SaidaSom.Ler(); } catch (Exception x) { Log.Escrever("sound output: " + x.Message); }
                    string s = new JavaScriptSerializer().Serialize(dados);
                    BeginInvoke((Action)(() => web.CoreWebView2.PostWebMessageAsJson(s)));
                };
                mandar(); // shows what is already known right away
                if (qual == "wifi") { Listas.ProcurarRedes(); Thread.Sleep(4000); mandar(); }
            }
            catch (Exception e) { Log.Escrever("list " + qual + ": " + e); }
        });
    }

    static bool abrirAoLigar; // "Start minimized" off: Windows starts the program with the panel open
    static void IniciarComWindows(bool sim)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RUN))
            if (sim) k.SetValue("WinQuickPanel", "\"" + Application.ExecutablePath + "\"" + (abrirAoLigar ? " --open" : "")); else k.DeleteValue("WinQuickPanel", false);
    }
    static bool IniciaComWindows { get { using (var k = Registry.CurrentUser.OpenSubKey(RUN)) return k != null && k.GetValue("WinQuickPanel") != null; } }
    bool Ligada(string chave) { return !config.ContainsKey(chave) || Convert.ToBoolean(config[chave]); } // settings that are on until turned off
    bool LigadaIA { get { return config.ContainsKey("ia") && Convert.ToBoolean(config["ia"]) && ConsumoIA.Existe || Array.IndexOf(Environment.GetCommandLineArgs(), "--demo") > 0; } } // off until turned on

    /* configuration: starts out equal to what the laptop already uses */
    static Dic Valores(bool tomada)
    {
        return new Dic { { "tela", Nativo.LerMinutos(SUB_VIDEO, VIDEOIDLE, tomada) }, { "susp", Nativo.LerMinutos(SUB_SLEEP, STANDBY, tomada) },
                         { "hib", Nativo.LerMinutos(SUB_SLEEP, HIBER, tomada) }, { "hz", Nativo.Hz() } };
    }
    void CarregarConfig()
    {
        Directory.CreateDirectory(Log.Pasta);
        if (File.Exists(arquivo))
            try { config = json.Deserialize<Dic>(File.ReadAllText(arquivo)); return; }
            catch (Exception e) { Log.Escrever("config: " + e.Message); File.Copy(arquivo, arquivo + ".broken", true); }
        var modos = new Dic();
        for (int i = 0; i < 4; i++) modos[i.ToString()] = new Dic { { "ac", Valores(true) }, { "dc", Valores(false) } };
        config = new Dic { { "tema", "win" }, { "claro", "auto" }, { "original", new Dic { { "ac", Valores(true) }, { "dc", Valores(false) } } }, { "modos", modos } };
        Salvar();
    }
    void Salvar() { File.WriteAllText(arquivo, json.Serialize(config)); }
    Dic D(object o) { return (Dic)o; }

    /* apply timeouts and refresh rate */
    static void Powercfg(string args)
    {
        var p = Process.Start(new ProcessStartInfo("powercfg.exe", args) { CreateNoWindow = true, UseShellExecute = false });
        p.WaitForExit(5000);
        if (!p.HasExited || p.ExitCode != 0) Log.Escrever("powercfg failed: " + args);
    }
    // only pictures: --teste-ver and --teste-temas look, they don't change timeouts or refresh rate
    static readonly bool SoFoto = Environment.GetCommandLineArgs().Length > 1 && (Environment.GetCommandLineArgs()[1] == "--teste-ver" || Environment.GetCommandLineArgs()[1] == "--teste-temas");
    void AplicarValores(Dic ac, Dic dc)
    {
        if (SoFoto) return;
        foreach (var f in new[] { new { n = "ac", v = ac }, new { n = "dc", v = dc } })
        {
            Powercfg("/change monitor-timeout-" + f.n + " " + Convert.ToInt32(f.v["tela"]));
            Powercfg("/change standby-timeout-" + f.n + " " + Convert.ToInt32(f.v["susp"]));
            Powercfg("/change hibernate-timeout-" + f.n + " " + Convert.ToInt32(f.v["hib"]));
        }
        int hz = Convert.ToInt32((naTomada ? ac : dc)["hz"]);
        Log.Escrever("mode " + modo + (naTomada ? " plugged in" : " on battery") + ": timeouts applied, " + hz + " Hz " + Nativo.MudarHz(hz, false));
    }
    void Aplicar()
    {
        // while the mode is being switched, the timeouts and refresh rate are already those of the new one, so the display changes only once
        int qual = PlanoPendente ? ModoDe(naTomada) : modo;
        if (qual < 0 || qual > 3) return;
        var m = D(D(config["modos"])[qual.ToString()]);
        AplicarValores(D(m["ac"]), D(m["dc"]));
    }
    void Restaurar()
    {
        var o = D(config["original"]);
        foreach (var m in D(config["modos"]).Values)
        {
            D(m)["ac"] = new Dic(D(o["ac"])); D(m)["dc"] = new Dic(D(o["dc"]));
        }
        Salvar(); Aplicar(); Enviar();
    }

    void Vigiar()
    {
        try
        {
            int m = Samsung.Existe ? Samsung.ModoAtual() : 0; // without Samsung modes there is a single set of timeouts
            bool t = fonteTeste ?? SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
            if (m != modo || t != naTomada) { modo = m; naTomada = t; Aplicar(); Enviar(); }
            if (teste == null || fonteTeste != null) SeguirEnergia();
            bool e = Escuro(); if (e != escuroVisto) { escuroVisto = e; Enviar(); } // the automatic theme follows Windows
        }
        catch (Exception e) { Log.Escrever("watch: " + e.Message); }
    }

    /* a performance mode for when the charger is connected and another for the battery */
    bool Plano { get { return Samsung.Existe && TemBateria && config.ContainsKey("plano") && Convert.ToBoolean(config["plano"]); } }
    bool? fonteTeste; // power source simulated by --teste-energia
    // a desktop has no battery: the panel shows a single set of timeouts (--sem-bateria simulates that in tests)
    public static bool TemBateria { get { return Array.IndexOf(Environment.GetCommandLineArgs(), "--sem-bateria") < 0 && (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0; } }
    bool escuroVisto; bool bloqueado; int tentativas; DateTime trocarEm = DateTime.MaxValue;

    // mode chosen for a power source; until something is chosen, it follows what is in use
    int ModoDe(bool tomada)
    {
        string k = tomada ? "modoac" : "modobat";
        return config.ContainsKey(k) ? Convert.ToInt32(config[k]) : tomada == naTomada && modo >= 0 ? modo : tomada ? 2 : 0;
    }
    // the charger was connected or removed and the mode hasn't been switched yet
    bool PlanoPendente { get { return Plano && !(config.ContainsKey("fonte") && Convert.ToBoolean(config["fonte"]) == naTomada); } }

    void MudarPlano(string k, string v)
    {
        int ac = ModoDe(true), bat = ModoDe(false);
        config["modoac"] = k == "modoac" ? int.Parse(v) : ac; config["modobat"] = k == "modobat" ? int.Parse(v) : bat;
        if (k == "plano") config["plano"] = !Plano;
        if (k == "plano" || k == (naTomada ? "modoac" : "modobat")) { config.Remove("fonte"); trocarEm = DateTime.Now; } // it's the one in use: switches now
        tentativas = 0; Salvar(); Enviar(); SeguirEnergia();
    }

    // "fonte" is the power source the mode was last switched for; a mode picked by hand stays until the charger is connected or removed
    void SeguirEnergia()
    {
        if (!Plano) return;
        if (!PlanoPendente) { trocarEm = DateTime.MaxValue; return; }
        if (trocarEm == DateTime.MaxValue) { trocarEm = DateTime.Now.AddSeconds(3); tentativas = 0; } // ignores a loose plug
        if (DateTime.Now < trocarEm || ocupado || bloqueado) return; // Samsung Settings can't be operated with the screen locked
        bool fonte = naTomada; int alvo = ModoDe(fonte);
        Action feito = () => { config["fonte"] = fonte; tentativas = 0; trocarEm = DateTime.MaxValue; Salvar(); if (modo != alvo) Aplicar(); };
        if (alvo == modo) { feito(); return; }
        trocarEm = DateTime.Now.AddHours(1); indo = alvo;
        IntPtr antes = Nativo.GetForegroundWindow();
        NaSamsung(Idioma.T("Trocando o modo...", "Switching mode..."), () => Samsung.MudarModo(alvo), () =>
        {
            IntPtr agora = Nativo.GetForegroundWindow();
            if (!Visible && antes != IntPtr.Zero && agora == IntPtr.Zero) Nativo.PegarFoco(antes); // gives the focus back
            if (Samsung.ModoAtual() == alvo) feito();
            else if (++tentativas >= 3) { Log.Escrever("charger: mode " + alvo + " not applied after 3 tries, trying again in 10 min"); tentativas = 0; trocarEm = DateTime.Now.AddMinutes(10); }
            else trocarEm = DateTime.Now.AddSeconds(20);
        });
    }

    /* shutdown timer */
    // on by default: only turning it off in the panel disables it
    bool ComDesvio { get { return !config.ContainsKey("desvio") || Convert.ToBoolean(config["desvio"]); } }
    bool Forcar { get { return config.ContainsKey("forcar") && Convert.ToBoolean(config["forcar"]); } }

    void LigarTimer(int segundos)
    {
        desligarEm = DateTime.Now.AddSeconds(segundos); avisou = segundos <= 60; aviso = "";
        Nativo.SetThreadExecutionState(0x80000001); // doesn't sleep while counting (the display may still turn off)
        if (teste == null) { config["desligar"] = desligarEm.ToString("o"); Salvar(); } // kept on disk: an update closes the program
        contagem.Start(); Log.Escrever("timer: shut down at " + desligarEm.ToString("HH:mm:ss")); Enviar();
    }
    void CancelarTimer()
    {
        contagem.Stop(); desligarEm = DateTime.MinValue; if (teste == null && config.Remove("desligar")) Salvar();
        Log.Escrever("timer: stopped");
        Nativo.SetThreadExecutionState(0x80000000);
        bandeja.Text = "WinQuickPanel"; Enviar();
    }
    void Contar()
    {
        TimeSpan falta = desligarEm - DateTime.Now;
        // if the laptop slept (lid closed) past the time, don't shut down right as someone opens it
        if (falta.TotalMinutes < -2) { CancelarTimer(); aviso = Idioma.T("Timer cancelado: a hora passou com o notebook suspenso", "Timer canceled: the time passed while the laptop was asleep"); Enviar(); return; }
        if (falta.TotalSeconds <= 0)
        {
            CancelarTimer();
            string args = "/s /t 0" + (Forcar ? " /f" : "");
            Log.Escrever("timer: shutdown " + args + (teste != null ? " (test: not executed)" : ""));
            if (teste == null) Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
            return;
        }
        if (!avisou && falta.TotalSeconds <= 60)
        {
            avisou = true;
            bandeja.ShowBalloonTip(15000, Idioma.T("Desligando em 1 minuto", "Shutting down in 1 minute"), Idioma.T("Abra o painel para cancelar.", "Open the panel to cancel."), ToolTipIcon.Warning);
            if (teste == null) Mostrar();
        }
        bandeja.Text = Idioma.T("Desliga em ", "Shuts down in ") + (int)falta.TotalHours + "h " + falta.Minutes + "min";
    }

    static bool Escuro()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(TEMA_WIN)) return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0; // a new profile may not have the key yet: light
    }

    void Enviar()
    {
        if (!pronto) return;
        aviaoVisto = ModoAviao.Ligado() ?? aviaoVisto; // a reading that fails once doesn't take the button away
        bool? wifi = Radios.Ligado("wifi"), bt = Radios.Ligado("bt"), aviao = aviaoQuer ?? aviaoVisto;
        if (aviaoQuer == null && aviao == false && wifi == null && bt == null && !Radios.Algum()) aviao = null; // no radio to turn off: no button
        var est = new Dic {
            { "config", config }, { "modo", modo }, { "indo", indo }, { "tomada", naTomada }, { "telas", Telas.Estado() }, { "vol", Som.Ler() }, { "mudo", Som.Mudo() },
            { "bateria", (int)Math.Round(SystemInformation.PowerStatus.BatteryLifePercent * 100) },
            { "hzs", Nativo.HzPossiveis() }, { "forcar", Forcar }, { "plano", Plano }, { "modoac", ModoDe(true) }, { "modobat", ModoDe(false) }, { "nova", Atualizacao.Estado }, { "novaVersao", Atualizacao.Nova }, { "versao", Atualizacao.Versao.ToString(3) }, { "desvio", ComDesvio },
            { "falta", desligarEm == DateTime.MinValue ? 0 : (int)Math.Ceiling((desligarEm - DateTime.Now).TotalSeconds) }, { "wifi", wifi }, { "noite", noiteQuer ?? LuzNoturna.Ligada() }, { "bt", bt }, { "aviao", aviao }, { "erroAviao", erroAviao }, { "samsung", samsung }, { "temSamsung", Samsung.Existe }, { "iniciarWindows", IniciaComWindows }, { "temBateria", TemBateria }, { "escuro", Escuro() }, { "ocupado", ocupado }, { "aviso", aviso },
            { "temIA", ConsumoIA.Existe }, { "ia", LigadaIA ? ConsumoIA.Estado() : null } };
        web.CoreWebView2.PostWebMessageAsJson(json.Serialize(est));
    }

    // everything that uses Samsung Settings runs off screen, one at a time
    void NaSamsung(string descricao, Action acao, Action depois = null)
    {
        if (ocupado) { fila.Enqueue(() => NaSamsung(descricao, acao, depois)); return; }
        ocupado = true; // one at a time
        aviso = descricao; Enviar();
        var t = new Thread(() =>
        {
            string erro = "";
            try { acao(); }
            catch (Exception e) { erro = Idioma.T("Não deu: ", "Failed: ") + e.Message; Log.Escrever(descricao + " " + e); }
            BeginInvoke((Action)(() =>
            {
                ocupado = false; aviso = erro;
                if (fila.Count == 0 || Samsung.ModoAtual() == indo) indo = -1;
                if (depois == null) GuardarSamsung();
                Vigiar();
                if (Visible) Activate();
                if (depois != null) depois();
                if (!ocupado && fila.Count > 0) fila.Dequeue()();
                Enviar();
            }));
        });
        t.SetApartmentState(ApartmentState.MTA); t.IsBackground = true; t.Start();
    }

    void GuardarSamsung()
    {
        var d = new Dic(); foreach (var p in samsung) d[p.Key] = p.Value;
        config["samsung"] = d; Salvar();
    }

    void LerSamsung(Action depois = null)
    {
        var lido = new Dictionary<string, bool>(); var falhas = new List<string>();
        NaSamsung(Idioma.T("Lendo o Samsung Settings...", "Reading Samsung Settings..."), () => Samsung.Ler(lido, falhas), () =>
        {
            foreach (var p in lido) samsung[p.Key] = p.Value;
            foreach (var f in falhas) Log.Escrever("read " + f);
            GuardarSamsung(); Enviar();
            if (depois != null) depois();
        });
    }

    void Receber(string texto)
    {
        try
        {
            var m = json.Deserialize<Dic>(texto);
            string a = (string)m["a"], v = m.ContainsKey("v") ? Convert.ToString(m["v"]) : "";
            if (a == "pronto") { pronto = true; Enviar(); if (teste != null) Testar(); else if (AbrirAoIniciar) { AbrirAoIniciar = false; AbrirPeloAtalho(); } }
            else if (a == "altura") MudarAltura(Escala(int.Parse(v)));
            else if (a == "abrindo") { MudarAltura(Escala(int.Parse(v))); if (indoAbrir) MostrarAgora(); }
            else if (a == "brilho") Brilho.Mudar(int.Parse(v));
            else if (a == "tela") Telas.Mudar(v, (string)m["q"], Convert.ToInt32(m["n"]));
            else if (a == "telaselo") { config["telasElo"] = !(config.ContainsKey("telasElo") && Convert.ToBoolean(config["telasElo"])); Salvar(); Enviar(); }
            else if (a == "timer") { int min = int.Parse(v); if (min >= 1 && min <= 1440) LigarTimer(min * 60); }
            else if (a == "timercancelar") CancelarTimer();
            else if (a == "timermais") { if (desligarEm != DateTime.MinValue) LigarTimer((int)Math.Ceiling((desligarEm - DateTime.Now).TotalSeconds) + 900); }
            else if (a == "desvio") { config["desvio"] = !ComDesvio; Salvar(); Desvio.Ligado = ComDesvio; Enviar(); }
            else if (a == "timerforcar") { config["forcar"] = !Forcar; Salvar(); Enviar(); }
            else if (a == "vol") { Som.MudarComSom(int.Parse(v)); Enviar(); }
            else if (a == "volvivo") Som.Mudar(int.Parse(v));
            else if (a == "volapp") Misturador.Mudar((string)m["m"], int.Parse(v));
            else if (a == "mudoapp") { Misturador.AlternarMudo(v); EnviarLista("som"); }
            else if (a == "saida") System.Threading.Tasks.Task.Run(() => { try { SaidaSom.Escolher(v); } catch (Exception x) { Log.Escrever("sound output: " + x.Message); } BeginInvoke((Action)(() => { EnviarLista("som"); Enviar(); })); });
            else if (a == "mudo") { Som.AlternarMudo(); Enviar(); }
            else if (a == "set")
            {
                D(D(D(config["modos"])[(string)m["m"]])[(string)m["f"]])[(string)m["k"]] = int.Parse(v);
                Salvar(); if ((string)m["m"] == modo.ToString()) Aplicar(); Enviar();
            }
            else if (a == "tema" || a == "claro") { config[a] = v; Salvar(); Enviar(); }
            else if (a == "fundo")
            {
                try { var c = ColorTranslator.FromHtml(v); BackColor = c; web.DefaultBackgroundColor = c; } catch { return; }
                if (!config.ContainsKey("fundo") || (string)config["fundo"] != v) { config["fundo"] = v; if (teste == null) Salvar(); }
            }
            else if (a == "cfg")
            {
                if (v == "iniciar") IniciarComWindows(!IniciaComWindows);
                else if (v == "ia") { config["ia"] = !LigadaIA; Salvar(); LerIA(); }
                else if (v == "minimizado" || v == "autoAtualizar")
                {
                    config[v] = !Ligada(v); Salvar();
                    abrirAoLigar = !Ligada("minimizado"); if (IniciaComWindows) IniciarComWindows(true); // rewrites the startup entry with or without --open
                }
                Enviar();
            }
            else if (!Samsung.Existe && (a == "modo" || a == "plano" || a == "modoac" || a == "modobat" || a == "samsung" || a == "hdr" || a == "ler")) return;
            else if (a == "modo") { int n = int.Parse(v); if (n != modo && indo < 0) { indo = n; NaSamsung(Idioma.T("Trocando o modo...", "Switching mode..."), () => Samsung.MudarModo(n)); } }
            else if (a == "plano" || a == "modoac" || a == "modobat") MudarPlano(a, v);
            else if (a == "samsung") NaSamsung(Idioma.T("Alterando na Samsung...", "Changing in Samsung Settings..."), () => Samsung.Alternar(v, samsung));
            else if (a == "hdr") NaSamsung(Idioma.T("Alterando o HDR+...", "Changing HDR+..."), () => Samsung.Hdr(v == "1", samsung));
            else if (a == "ler") LerSamsung();
            else if (a == "radio")
            {
                try { Radios.Definir(v, Radios.Ligado(v) != true); }
                catch (Exception e) { Log.Escrever("radio " + v + ": " + e.Message); aviso = (v == "wifi" ? "Wi-Fi: " : "Bluetooth: ") + e.Message; }
                Enviar(); EnviarLista(v, 2500); // the button shows the real state, also after a refusal
            }
            else if (a == "aviao") AlternarAviao();
            else if (a == "lista") EnviarLista(v);
            else if (a == "conectarwifi") ConectarWifi(v, m.ContainsKey("senha") ? Convert.ToString(m["senha"]) : "", !m.ContainsKey("quer") || Convert.ToString(m["quer"]) != "0");
            else if (a == "conectarbt") ConectarBluetooth(v, !m.ContainsKey("quer") || Convert.ToString(m["quer"]) != "0");
            else if (a == "esquecerwifi") EsquecerWifi(v);
            else if (a == "removerbt") RemoverBluetooth(v, m.ContainsKey("e") ? Convert.ToString(m["e"]) : "");
            else if (a == "noite") { noiteQuer = v == "1" ? true : v == "0" ? false : LuzNoturna.Ligada() != true; AplicarNoite(); }
            else if (a == "agenda")
            {
                bool ligada = false; bool deu = false;
                NaSamsung(Idioma.T("Alterando a programação...", "Changing the schedule..."), () => { ligada = LuzNoturna.Programacao(); deu = true; }, () =>
                {
                    if (deu) { samsung["agenda"] = ligada; GuardarSamsung(); Enviar(); }
                });
            }
            else if (a == "escuro")
            {
                int claro = Escuro() ? 1 : 0;
                using (var k = Registry.CurrentUser.CreateSubKey(TEMA_WIN)) { k.SetValue("AppsUseLightTheme", claro); k.SetValue("SystemUsesLightTheme", claro); }
                Enviar();
            }
            else if (a == "midia")
            {
                byte vk = v == "ant" ? (byte)0xB1 : v == "prox" ? (byte)0xB0 : (byte)0xB3;
                Nativo.keybd_event(vk, 0, 1, UIntPtr.Zero); Nativo.keybd_event(vk, 0, 3, UIntPtr.Zero);
                LerMusica(350); // shows the new track right away
            }
            else if (a == "abrir" && (v.StartsWith("ms-settings:") || v.StartsWith("samsungsettings15:"))) { if (v.StartsWith("samsungsettings15:")) Samsung.Limpar(); Process.Start(v); Esconder(); }
            else if (a == "procurar") Atualizacao.ProcurarAgora(() => BeginInvoke((Action)Enviar));
            else if (a == "projeto") { Process.Start(Atualizacao.PROJETO); Esconder(); }
            else if (a == "novaversao") Atualizacao.Instalar(() => BeginInvoke((Action)Enviar));
            else if (a == "novapagina") { Process.Start(Atualizacao.PAGINA); Esconder(); }
            else if (a == "fechar") Esconder();
        }
        catch (Exception e) { Log.Escrever("message " + (texto.Contains("\"senha\"") ? "(contains a password)" : texto) + ": " + e); }
    }

    /* --teste <folder>: checks reading, switches mode (and back) and takes a picture of the panel. --teste-ver <folder>: picture only */
    // switches mode, hides the window halfway, checks that it finishes and goes back to the previous mode
    async void TesteModo()
    {
        int antes = modo;
        foreach (int alvo in new[] { antes == 2 ? 1 : 2, antes })
        {
            var r = Stopwatch.StartNew();
            Receber("{\"a\":\"modo\",\"v\":\"" + alvo + "\"}");
            await System.Threading.Tasks.Task.Delay(600);
            if (alvo != antes)
            {
                using (var f = File.Create(Path.Combine(teste, "app.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
                Hide();
            }
            while (ocupado) await System.Threading.Tasks.Task.Delay(50);
            Log.Escrever("TESTE modo para " + alvo + ": ficou " + Samsung.ModoAtual() + " em " + r.ElapsedMilliseconds + " ms, janela visível=" + Visible + ", indo=" + indo + " " + aviso);
        }
        Application.Exit();
    }
    // a picture of each theme, light and dark, without saving the choice
    async void TesteTemas()
    {
        foreach (var t in new[] { "win", "t-mac", "t-neu", "t-oneui" })
            foreach (var c in new[] { "claro", "escuro" })
            {
                config["tema"] = t; config["claro"] = c; Enviar();
                await System.Threading.Tasks.Task.Delay(900);
                using (var f = File.Create(Path.Combine(teste, t + "-" + c + ".png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
                await web.CoreWebView2.ExecuteScriptAsync("abrirLista('plano')"); await System.Threading.Tasks.Task.Delay(600);
                using (var f = File.Create(Path.Combine(teste, t + "-" + c + "-plano.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
                await web.CoreWebView2.ExecuteScriptAsync("voltar()");
            }
        Application.Exit();
    }
    // pretends the charger was removed and connected again, checking the mode each time
    async void TesteEnergia()
    {
        bool antes = naTomada;
        if (!Plano) Receber("{\"a\":\"plano\"}");
        foreach (bool f in new[] { !antes, antes })
        {
            Hide(); await System.Threading.Tasks.Task.Delay(500); // closed, as in normal use
            IntPtr foco = Nativo.GetForegroundWindow(); var r = Stopwatch.StartNew();
            fonteTeste = f; int alvo = ModoDe(f);
            while (r.ElapsedMilliseconds < 40000 && (Samsung.ModoAtual() != alvo || ocupado || Convert.ToBoolean(config["fonte"]) != f)) await System.Threading.Tasks.Task.Delay(100);
            await System.Threading.Tasks.Task.Delay(1000);
            Log.Escrever("TESTE energia " + (f ? "na tomada" : "na bateria") + ": queria " + alvo + ", ficou " + Samsung.ModoAtual() + " em " + r.ElapsedMilliseconds + " ms, " + Nativo.Hz() + " Hz, foco mantido=" + (foco == Nativo.GetForegroundWindow()) + " " + aviso);
            Show(); await System.Threading.Tasks.Task.Delay(500);
            using (var arq = File.Create(Path.Combine(teste, f ? "tomada.png" : "bateria.png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, arq);
        }
        Application.Exit();
    }
    /* --teste-aviao: turns airplane mode on and off for real (the network drops for a few seconds), then four quick clicks, which must
       end where they started. --teste-aviao-falso: slow answers and failures, on a made-up switch. Both leave it off */
    async void TesteAviao(bool falso)
    {
        if (falso) ModoAviao.Teste = new ModoAviao.Falso();
        else if (ModoAviao.Ligado() != false) { Log.Escrever("TESTE avião: já ligado ou não existe, nada feito"); Application.Exit(); return; }
        Func<System.Threading.Tasks.Task> clicar = async () =>
        {
            if (await web.CoreWebView2.ExecuteScriptAsync("(b=>b?(b.click(),1):0)(document.querySelector('[data-a=aviao]'))") != "1") throw new Exception("o botão não está no painel");
            await System.Threading.Tasks.Task.Delay(120);
        };
        Func<System.Threading.Tasks.Task> assentar = async () => { for (int i = 0; aviaoIndo && i < 100; i++) await System.Threading.Tasks.Task.Delay(100); await System.Threading.Tasks.Task.Delay(200); };
        Action<string, bool> conferir = (q, ok) => Log.Escrever("TESTE avião " + (ok ? "OK" : "FALHOU") + " " + q + ": avião=" + ModoAviao.Ligado() + " wifi=" + Radios.Ligado("wifi") + " bt=" + Radios.Ligado("bt") + " erro=" + erroAviao);
        Func<string, System.Threading.Tasks.Task> foto = async n => { using (var f = File.Create(Path.Combine(teste, n + ".png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f); };
        try
        {
            if (falso)
            {
                var x = ModoAviao.Teste;
                x.MudoMs = 800; await clicar(); await assentar(); conferir("resposta lenta", x.Ligado && erroAviao == "");
                x.MudoMs = 0; await clicar(); await assentar(); conferir("desligar", !x.Ligado && erroAviao == "");
                x.MudoMs = 2600; await clicar(); await System.Threading.Tasks.Task.Delay(400); x.MudoMs = 0; await clicar(); await assentar(); conferir("ligar sem confirmação e desligar no meio", !x.Ligado && erroAviao == "" && x.Gravacoes == 4);
                x.MudoAte = DateTime.Now.AddSeconds(1.5); await clicar(); await assentar(); conferir("clique sem leitura não grava nada", x.Gravacoes == 4 && erroAviao != ""); await foto("aviao-erro");
                await System.Threading.Tasks.Task.Delay(1500); await clicar(); await assentar(); conferir("o erro some no próximo clique", x.Ligado && erroAviao == "");
                x.MudoMs = 2600; await clicar(); await assentar(); conferir("falha de verdade avisa", erroAviao != ""); x.MudoMs = 0;
            }
            else
            {
                bool? wifi = Radios.Ligado("wifi"), bt = Radios.Ligado("bt"); // what must come back
                foreach (bool q in new[] { true, false })
                {
                    var r = Stopwatch.StartNew(); await clicar(); await assentar();
                    conferir((q ? "ligar" : "desligar") + " em " + r.ElapsedMilliseconds + " ms", ModoAviao.Ligado() == q);
                    if (ModoAviao.Ligado() != q) return;
                    await System.Threading.Tasks.Task.Delay(5000); conferir("5 s depois", q ? Radios.Ligado("wifi") != true && Radios.Ligado("bt") != true : Radios.Ligado("wifi") == wifi && Radios.Ligado("bt") == bt); await foto(q ? "aviao-ligado" : "aviao-desligado");
                }
                for (int i = 0; i < 4; i++) await clicar();
                await assentar(); await System.Threading.Tasks.Task.Delay(5000); conferir("4 cliques rápidos", ModoAviao.Ligado() == false && Radios.Ligado("wifi") == wifi && Radios.Ligado("bt") == bt);
            }
        }
        catch (Exception e) { Log.Escrever("TESTE avião FALHOU: " + e.Message); }
        finally
        {
            for (int i = 0; aviaoIndo && i < 100; i++) { Application.DoEvents(); Thread.Sleep(100); }
            try { if (ModoAviao.Ligado() != false) ModoAviao.Definir(false); } catch (Exception e) { Log.Escrever("TESTE avião: não voltou: " + e.Message); }
            Application.Exit();
        }
    }
    bool testando;
    void Testar()
    {
        if (testando) return; testando = true;
        Action foto = async () =>
        {
            await System.Threading.Tasks.Task.Delay(1500);
            using (var f = File.Create(Path.Combine(teste, "app.png")))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
            Application.Exit();
        };
        Vigiar();
        Log.Escrever("TESTE modo=" + modo + " brilho=" + Brilho.Ler() + " vol=" + Som.Ler() + " hz=" + Nativo.Hz() + " possiveis=" + string.Join(",", Nativo.HzPossiveis()));
        foreach (var h in Nativo.HzPossiveis()) Log.Escrever("TESTE " + h + " Hz: " + Nativo.MudarHz(h, true));
        if (Environment.GetCommandLineArgs()[1] == "--teste-ver") { foto(); return; }
        if (Environment.GetCommandLineArgs()[1] == "--teste-temas") { TesteTemas(); return; }
        if (Environment.GetCommandLineArgs()[1] == "--teste-energia") { TesteEnergia(); return; }
        if (Environment.GetCommandLineArgs()[1] == "--teste-mudo")
        {
            bool antes = Som.Mudo(); int vol = Som.Ler();
            Som.AlternarMudo(); bool meio = Som.Mudo(); Enviar();
            if (!meio) Som.AlternarMudo(); // makes sure it is muted, to check that changing the volume unmutes
            Som.MudarComSom(vol); bool depois = Som.Mudo();
            if (antes != depois) Som.AlternarMudo();
            Log.Escrever("TESTE mudo: " + antes + " -> " + meio + ", mexer no volume deixou " + depois + ", no fim " + Som.Mudo() + " volume " + vol + " -> " + Som.Ler());
            foto(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-som")
        {
            foreach (var i in Misturador.Ler())
            {
                string id = (string)i["id"]; int vol = (int)i["vol"]; bool mudo = (bool)i["mudo"];
                Func<Dic> ver = () => Misturador.Ler().Find(x => (string)x["id"] == id);
                Misturador.Mudar(id, vol == 50 ? 60 : 50); var b = ver(); Misturador.Mudar(id, vol);
                Misturador.AlternarMudo(id); var c = ver(); if ((bool)c["mudo"] != mudo) Misturador.AlternarMudo(id);
                var f = ver();
                Log.Escrever("TESTE som " + i["nome"] + ": " + vol + " -> " + b["vol"] + " -> " + f["vol"] + ", mudo " + mudo + " -> " + c["mudo"] + " -> " + f["mudo"] + ", ícone " + (((string)i["icone"]).Length > 0));
            }
            web.CoreWebView2.ExecuteScriptAsync("abrirLista('som')");
            foto(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-musica")
        {
            // in the background, as in normal use: on the window thread the cover never arrives
            System.Threading.Tasks.Task.Run(() =>
            {
                var eu = Process.GetCurrentProcess();
                for (int i = 0; i < 25; i++)
                {
                    eu.Refresh(); var antes = eu.TotalProcessorTime; var r = Stopwatch.StartNew(); Dic m = null;
                    try { m = Musica.Ler(); } catch (Exception e) { Log.Escrever("TESTE música: " + e); }
                    eu.Refresh();
                    if (i < 6 || i == 24) Log.Escrever("TESTE música leitura " + i + ": " + r.ElapsedMilliseconds + " ms, processador " + (eu.TotalProcessorTime - antes).TotalMilliseconds + " ms, achou=" + (m != null) + (m == null ? "" : ", capa " + ((string)m["capa"]).Length / 1024 + " KB, tocando=" + m["tocando"] + ", fonte=" + m["fonte"] + ", tempo " + m["pos"] + "/" + m["total"]));
                    if (i == 24) Post(new Dic { { "musica", m } });
                }
                BeginInvoke(foto);
            });
            return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-modo")
        {
            TesteModo(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-animacao")
        {
            var r = Stopwatch.StartNew(); Mostrar(); Log.Escrever("TESTE abrir " + r.ElapsedMilliseconds + " ms, ficou em " + Location);
            r.Restart(); Esconder(); Log.Escrever("TESTE fechar " + r.ElapsedMilliseconds + " ms, visível=" + Visible);
            Show(); foto(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-atualizar")
        {
            Atualizacao.Instalar(() => Log.Escrever("TESTE update: state " + Atualizacao.Estado));
            var fim = new Timer(); fim.Interval = 20000; fim.Tick += (a, b) => Application.Exit(); fim.Start(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-area")
        {
            // the area calculation against taskbars seen on real PCs (the desktop one came from its own log)
            var agora = new DateTime(2026, 12, 15, 2, 28, 0);
            Func<string, int, int, string, Desvio.Peca> pc = (c, x, w, n) => new Desvio.Peca { Classe = "SystemTray." + c, R = new Rectangle(x, 1392, w, 48), Nome = n ?? "" };
            var mic = pc("AccentText", 2378, 32, "Privacidade Microfone em uso"); var rede = pc("AccentButton", 2414, 24, "Rede"); var vol = pc("OmniButtonRight", 2442, 24, "Volume");
            var rel = pc("OmniButton", 2474, 70, "Relógio 02:28 \u200E15/\u200E12/\u200E2026"); var sino = pc("OmniButtonRight", 2548, 24, "Notificações");
            var relL = pc("OmniButtonLeft", 2474, 70, "Relógio 02:28 \u200E15/\u200E12/\u200E2026");
            var casos = new List<Tuple<string, List<Desvio.Peca>, Rectangle>> {
                Tuple.Create("desktop (table)", new List<Desvio.Peca> { mic, rede, vol, rel }, new Rectangle(2414, 1392, 52, 48)),
                Tuple.Create("desktop with bell", new List<Desvio.Peca> { mic, rede, vol, rel, sino }, new Rectangle(2414, 1392, 52, 48)),
                Tuple.Create("desktop without microphone", new List<Desvio.Peca> { rede, vol, rel }, new Rectangle(2414, 1392, 52, 48)),
                Tuple.Create("desktop, clock as OmniButtonLeft with bell", new List<Desvio.Peca> { mic, rede, vol, relL, sino }, new Rectangle(2414, 1392, 52, 48)),
                Tuple.Create("clock in English, 12 h", new List<Desvio.Peca> { rede, vol, pc("OmniButton", 2474, 70, "Clock 2:28 AM 12/15/2026") }, new Rectangle(2414, 1392, 52, 48)),
                Tuple.Create("laptop with battery", new List<Desvio.Peca> { pc("AccentText", 2477, 48, "Microfone"), pc("AccentButton", 2531, 36, "Rede"), pc("OmniButtonCenter", 2573, 36, "Volume"), pc("AccentButton", 2615, 82, "Bateria"), pc("OmniButtonLeft", 2709, 105, "Relógio 02:28 15/12/2026"), pc("OmniButtonRight", 2820, 36, "Notificações") }, new Rectangle(2531, 1392, 166, 48)),
                Tuple.Create("no clock: nothing is redirected", new List<Desvio.Peca> { mic, rede, vol, sino }, Rectangle.Empty) };
            int certos = 0;
            foreach (var c in casos)
            {
                var r = Desvio.CalcularArea(c.Item2, agora);
                if (r == c.Item3) certos++;
                Log.Escrever("TESTE area " + c.Item1 + ": " + (r == c.Item3 ? "ok" : "WRONG, got " + r + " expected " + c.Item3));
            }
            Log.Escrever("TESTE area: " + certos + " of " + casos.Count + " right");
            Application.Exit(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-desvio")
        {
            int cliques = 0;
            // --rapido: the real panel opens and closes on each click, like someone clicking fast
            bool rapido = Array.IndexOf(Environment.GetCommandLineArgs(), "--rapido") > 0;
            Desvio.Localizar(); Log.Escrever("TESTE desvio área=" + Desvio.Area);
            var antes = Cursor.Position; Desvio.Ligado = true;
            if (rapido)
            {
                // clicks from another thread, also while the panel is sliding, every 450 ms
                new Thread(() =>
                {
                    Thread.Sleep(1500); var c = new Point(Desvio.Area.X + Desvio.Area.Width / 2, Desvio.Area.Y + Desvio.Area.Height / 2);
                    for (int i = 0; i < 20; i++) { Cursor.Position = c; Nativo.mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(60); Nativo.mouse_event(4, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(450); }
                    Thread.Sleep(1500); Cursor.Position = antes;
                    BeginInvoke((Action)(() => { Desvio.Ligado = false; Log.Escrever("TESTE desvio rápido: o painel pegou " + Desvio.Engolidos + " de 20 cliques"); if (Visible) Esconder(); Application.Exit(); }));
                }) { IsBackground = true }.Start();
                return;
            }
            // clicks the real icons read from the taskbar (not the center of the area the program computed): each button
            // piece left of the clock must open the panel; the microphone notice and the clock must never be inside the area
            var pecas = Desvio.LerPecas() ?? new List<Desvio.Peca>();
            Log.Escrever("TESTE desvio pieces: " + string.Join(" ", pecas));
            int fora = 0;
            foreach (var x in pecas)
                if ((x.Classe == "SystemTray.AccentText" || x.Nome.StartsWith("Relógio") || x.Nome.StartsWith("Clock") || x.Classe == "SystemTray.ShowDesktopButton" || x.Classe == "SystemTray.NormalButton")
                    && Desvio.Area.Contains(x.R.X + x.R.Width / 2, x.R.Y + x.R.Height / 2)) { fora++; Log.Escrever("TESTE desvio WRONG: " + x + " (" + x.Nome.Split('\n')[0] + ") is inside the area"); }
            // checks the area against the icons read from the taskbar, without clicking (clicks would land wherever the person's mouse is)
            var dentro = pecas.FindAll(x => Desvio.Area.Contains(x.R.X + x.R.Width / 2, x.R.Y + x.R.Height / 2));
            Log.Escrever("TESTE desvio: area " + Desvio.Area + " has " + string.Join(" ", dentro) + "; " + fora + " wrong pieces inside");
            Application.Exit(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-timer")
        {
            LigarTimer(4);
            var espera = new Timer(); espera.Interval = 7000;
            espera.Tick += (a, b) => { espera.Stop(); Log.Escrever("TESTE timer depois de zerar, ligado=" + contagem.Enabled); LigarTimer(5400); foto(); };
            espera.Start(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-tudo")
        {
            var inicio = new Dictionary<string, bool>(); var fim = new Dictionary<string, bool>(); var falhas = new List<string>();
            NaSamsung("t", () => Samsung.Ler(inicio, falhas), () =>
            {
                foreach (var p in inicio) Log.Escrever("TUDO antes " + p.Key + "=" + p.Value);
                foreach (var c in Samsung.Chaves)
                {
                    string k = c[0]; var e1 = new Dictionary<string, bool>(); var e2 = new Dictionary<string, bool>();
                    NaSamsung("t", () => { Samsung.Alternar(k, e1); Samsung.Alternar(k, e2); }, () =>
                        Log.Escrever("TUDO " + k + ": " + (e1.ContainsKey(k) && e2.ContainsKey(k) && e1[k] != inicio[k] && e2[k] == inicio[k] ? "OK" : "FALHOU") + " " + aviso));
                }
                var h = new Dictionary<string, bool>();
                NaSamsung("t", () => { Samsung.Hdr(!inicio["hdr"], h); Samsung.Hdr(inicio["hdr"], h); }, () => Log.Escrever("TUDO hdr: " + (aviso == "" ? "OK" : "FALHOU " + aviso)));
                bool a1 = false, a2 = false;
                NaSamsung("t", () => { a1 = LuzNoturna.Programacao(); a2 = LuzNoturna.Programacao(); }, () => Log.Escrever("TUDO programação: " + (a1 != a2 ? "OK" : "FALHOU") + " ficou=" + a2 + " " + aviso));
                NaSamsung("t", () => Samsung.Ler(fim, falhas), () =>
                {
                    foreach (var p in inicio) if (!fim.ContainsKey(p.Key) || fim[p.Key] != p.Value) Log.Escrever("TUDO DIFERENTE no fim: " + p.Key);
                    foreach (var f in falhas) Log.Escrever("TUDO falha " + f);
                    Log.Escrever("TUDO fim, modo=" + Samsung.ModoAtual());
                    foto();
                });
            });
            return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-samsung")
        {
            var est = new Dictionary<string, bool>();
            NaSamsung("t", () => Samsung.Alternar("protecao", est), () =>
            {
                Log.Escrever("TESTE proteção agora " + (est.ContainsKey("protecao") ? est["protecao"].ToString() : "?") + " " + aviso);
                NaSamsung("t", () => Samsung.Alternar("protecao", est), () =>
                {
                    Log.Escrever("TESTE proteção voltou " + (est.ContainsKey("protecao") ? est["protecao"].ToString() : "?") + " " + aviso);
                    foto();
                });
            });
            return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-lista")
        {
            string qual = Environment.GetCommandLineArgs()[3];
            if (qual == "wifi") { Listas.ProcurarRedes(); Thread.Sleep(4000); }
            var itens = qual == "wifi" ? Listas.Wifi() : Listas.Bluetooth();
            foreach (var i in itens) Log.Escrever("TESTE " + qual + ": " + json.Serialize(i));
            if (qual == "bt")
                foreach (var i in itens)
                    if ((bool)i["audio"] && !(bool)i["ligado"]) // asking to disconnect what is already disconnected changes nothing
                        Log.Escrever("TESTE driver " + i["nome"] + ": " + AudioBluetooth.Pedir((string)i["nome"], false) + " comando(s) aceito(s)");
            web.CoreWebView2.ExecuteScriptAsync("abrirLista('" + qual + "');setTimeout(()=>document.querySelector('.itens .item').click(),900)");
            foto(); return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-chaves")
        {
            foreach (var k in new[] { "wifi", "bt" })
            {
                bool? estado = Radios.Ligado(k);
                try { if (estado != null) Radios.Definir(k, estado.Value); Log.Escrever("TESTE " + k + " ligado=" + estado + " permissão ok"); }
                catch (Exception e) { Log.Escrever("TESTE " + k + ": " + e.Message); }
            }
            bool? antes = LuzNoturna.Ligada();
            LuzNoturna.Alternar(); Log.Escrever("TESTE luz noturna: " + antes + " -> " + LuzNoturna.Ligada());
            LuzNoturna.Alternar(); Log.Escrever("TESTE luz noturna voltou: " + LuzNoturna.Ligada());
            foto();
            return;
        }
        if (Environment.GetCommandLineArgs()[1] == "--teste-aviao") { TesteAviao(false); return; }
        if (Environment.GetCommandLineArgs()[1] == "--teste-aviao-falso") { TesteAviao(true); return; }
        if (Environment.GetCommandLineArgs()[1] != "--teste") { Log.Escrever("TESTE desconhecido"); Application.Exit(); return; }
        int original = modo, outro = original == 2 ? 1 : 2;
        LerSamsung(() =>
        {
            var b = new StringBuilder(); foreach (var p in samsung) b.Append(p.Key + "=" + p.Value + " ");
            Log.Escrever("TESTE leitura: " + b);
            NaSamsung("Testando...", () => Samsung.MudarModo(outro), () =>
            {
                Log.Escrever("TESTE trocou para " + outro + ": " + Samsung.ModoAtual() + " " + aviso);
                NaSamsung("Voltando...", () => Samsung.MudarModo(original), () =>
                {
                    Log.Escrever("TESTE voltou para " + original + ": " + Samsung.ModoAtual() + " " + aviso);
                    foto();
                });
            });
        });
    }
}

static class Programa
{
    [STAThread]
    static void Main(string[] args)
    {
        bool primeiro;
        using (var trava = new Mutex(true, "WinQuickPanel", out primeiro))
        {
            // opening it again (desktop shortcut) shows the panel of the instance already running
            var abrir = new EventWaitHandle(false, EventResetMode.AutoReset, "WinQuickPanelAbrir");
            if (!primeiro) { abrir.Set(); return; }
            Nativo.SetProcessDPIAware();
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; // fewer long pauses, which could make the mouse hook late
            Application.EnableVisualStyles();
            string teste = args.Length > 1 && args[0].StartsWith("--teste") ? args[1] : null;
            var p = new Painel(teste) { AbrirAoIniciar = Array.IndexOf(args, "--open") >= 0 };
            var ctx = new ApplicationContext();
            p.Show();
            if (teste == null)
            {
                var ouvir = new Thread(() => { while (true) { abrir.WaitOne(); p.AbrirPeloAtalho(); } });
                ouvir.IsBackground = true; ouvir.Start();
            }
            Application.Run(ctx);
        }
    }
}
