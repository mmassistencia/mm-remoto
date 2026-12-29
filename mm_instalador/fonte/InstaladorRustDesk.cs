// MM Remoto - instalador do acesso remoto da MM Assistencia Tecnica.
// Por dentro instala o RustDesk com servidor proprio e uma senha UNICA por computador (sorteada aqui
// e cadastrada no servidor da MM, que a mostra no catalogo do tecnico); por fora mostra a marca MM.
// Compilado com o csc do .NET Framework 4 (C# 5) - veja compilar.ps1.
//
// Parametros de teste (nao instalam nada):
//   --preview          simula a instalacao na janela
//   --snapshot <pasta> salva PNGs das telas (instalando, pronto, erro) e fecha
using System;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Marca
{
    public const string Nome = "MM Remoto";
    // Cores aprovadas em 29/12/2026. O instalador acompanha o tema do Windows.
    public static readonly bool Escuro = TemaEscuro();
    public static readonly Color Azul = Color.FromArgb(0x0f, 0x62, 0xa8);
    public static readonly Color Laranja = Color.FromArgb(0xf2, 0x8a, 0x2e);
    public static readonly Color LaranjaEscuro = Color.FromArgb(0xe5, 0x7d, 0x20); // so com o mouse em cima
    public static readonly Color Verde = Color.FromArgb(0x1f, 0xa8, 0x55);
    public static readonly Color Erro = Color.FromArgb(0xd6, 0x45, 0x45);
    public static readonly Color Janela = Escuro ? Color.FromArgb(0x12, 0x1a, 0x23) : Color.White;
    public static readonly Color Painel = Escuro ? Color.FromArgb(0x1c, 0x27, 0x33) : Color.FromArgb(0xf4, 0xf7, 0xfb);
    public static readonly Color Fundo = Escuro ? Color.FromArgb(0x24, 0x36, 0x4a) : Color.FromArgb(0xe8, 0xf1, 0xfb);
    public static readonly Color Titulo = Escuro ? Color.FromArgb(0xe4, 0xeb, 0xf3) : Color.FromArgb(0x12, 0x35, 0x5b);
    public static readonly Color Texto = Escuro ? Color.FromArgb(0xe4, 0xeb, 0xf3) : Color.FromArgb(0x1b, 0x2a, 0x3a);
    public static readonly Color Suave = Escuro ? Color.FromArgb(0xa3, 0xb1, 0xbf) : Color.FromArgb(0x5a, 0x6b, 0x7d);
    public static readonly Color Linha = Escuro ? Color.FromArgb(0x34, 0x43, 0x4f) : Color.FromArgb(0xdb, 0xe4, 0xee);
    public static readonly Color Destaque = Escuro ? Color.FromArgb(0x6d, 0xb3, 0xec) : Azul;

    static bool TemaEscuro()
    {
        string[] a = Environment.GetCommandLineArgs(); // --claro / --escuro: so para as fotos
        if (Array.IndexOf(a, "--escuro") > 0) return true;
        if (Array.IndexOf(a, "--claro") > 0) return false;
        try
        {
            return 0.Equals(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1));
        }
        catch { return false; }
    }

    // Cantos arredondados desenhados (Region deixaria a borda serrilhada)
    public static void Redondo(Graphics g, Rectangle r, int raio, Color fundo, Color borda)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = raio * 2;
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            p.CloseFigure();
            using (SolidBrush b = new SolidBrush(fundo)) g.FillPath(b, p);
            using (Pen c = new Pen(borda)) g.DrawPath(c, p);
        }
    }
    public const string WhatsApp = "(16) 99962-2334";
}

static class Instalacao
{
    const string Server = "164.152.242.88"; // IP direto: o nome passa pelo proxy Cloudflare da HostGator
    const string Key = "BiOSrZI9fKus4Qh+ahpKJPwcAszcIhIEf2t4VtF9wDo=";
    const string ApiServer = "https://remoto.mmassistencia.com.br";
    const string Config = "9JSPvR0d5YEdWRDdyYWRJhWSjp3cBN2dQp0SwhWYrgWU0MXdLZWOJplcT9UaCJiOikXZrJCLiInYu02bj5SYpNmblR3cpN3ch1Wbu8Gdv1WZy9yL6MHc0RHaiojIpBXYiwiI4gjLyQjMuITNx4CN2EjI6ISehxWZyJCLigDOuIDNy4iM1EjL0YTMiojI0N3boJye";
    // Nao ha mais senha padrao: cada computador sorteia a sua (GerarSenha) e a cadastra no servidor.
    public static bool SoTrocou;      // ja tinha o MM Remoto: ID, senha e cadastro ficaram como estavam
    public static bool TrocaAdiada;   // alguem conectado agora: o atualizador termina depois
    public static bool Cadastrado; // false = a senha nao chegou ao servidor (mostrado na tela final)

    // MM Remoto = RustDesk recompilado com APP_NAME "MMRemoto" (servico, pasta e config com esse nome).
    const string Servico = "MMRemoto";

    static string NetExe
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "net.exe"); }
    }

    static string ProgramFiles
    {
        get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); }
    }

    static string RdPath
    {
        get { return Path.Combine(ProgramFiles, "MMRemoto", "MMRemoto.exe"); }
    }

    // RustDesk original instalado antes (versoes antigas deste instalador)
    static string RdAntigo
    {
        get { return Path.Combine(ProgramFiles, "RustDesk", "rustdesk.exe"); }
    }

    // Configuracao do servico (onde ficam o ID e as chaves deste computador)
    static string PastaConfig(string app)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "ServiceProfiles", "LocalService", "AppData", "Roaming", app, "config");
    }

    // etapa(indice) e chamado antes de cada uma das 4 etapas. Devolve o ID.
    public static string Executar(Action<int> etapa)
    {
        etapa(0);
        // Instalacao que parou no meio ou nao conseguiu cadastrar: a senha se perdeu, entao refaz do ponto de configurar
        if (File.Exists(RdPath) && !File.Exists(Pendente)) return SoTrocar(etapa);
        try { ChavePc(); File.WriteAllText(Pendente, ""); } catch { } // ChavePc cria a pasta privada
        byte[][] configAntiga = null;
        // Quem ja tinha o RustDesk da MM continua com o mesmo ID no MM Remoto
        if (File.Exists(RdAntigo)) configAntiga = LerConfigAntiga();
        string aberto = null;
        if (!Instalado)
        {
            aberto = ExtrairPacote(true);
            string programa = Path.Combine(aberto, "MMRemoto.exe");
            Process.Start(new ProcessStartInfo(programa, "--silent-install") { UseShellExecute = false });
            int tentativas = 0;
            while (!Instalado)
            {
                Thread.Sleep(2000);
                if (++tentativas > 60) throw new Exception("A instalação não terminou em 2 minutos.");
            }
        }
        Thread.Sleep(6000);

        if (configAntiga != null)
        {
            Run(NetExe, "stop RustDesk"); // os dois nao podem ficar online com o mesmo ID
            Run(NetExe, "stop " + Servico);
            try
            {
                string dir = PastaConfig("MMRemoto");
                Directory.CreateDirectory(dir);
                if (configAntiga[0] != null) File.WriteAllBytes(Path.Combine(dir, "MMRemoto.toml"), configAntiga[0]);
                if (configAntiga[1] != null) File.WriteAllBytes(Path.Combine(dir, "MMRemoto2.toml"), configAntiga[1]);
            }
            catch { } // sem a copia o computador so ganha um ID novo
            Run(NetExe, "start " + Servico);
            Thread.Sleep(5000);
        }

        etapa(1);
        EsperarServico();
        Rd("--config", Config);
        Rd("--option", "custom-rendezvous-server", Server);
        Rd("--option", "relay-server", Server);
        Rd("--option", "key", Key);
        Rd("--option", "api-server", ApiServer);

        etapa(2);
        string senha = GerarSenha();
        DefinirSenha(senha);
        Rd("--option", "verification-method", "use-both-passwords");

        etapa(3);
        Run(NetExe, "stop " + Servico);
        Run(NetExe, "start " + Servico);
        Thread.Sleep(5000);
        if (File.Exists(RdAntigo)) RemoverRustDeskAntigo();
        try { Atalhos.TrocarParaMarca(RdPath); } catch { } // visual: nunca deve impedir a instalacao

        string id = Rd("--get-id").Trim();
        if (id.Length == 0) throw new Exception("Não foi possível ler o ID deste computador.");
        Cadastrado = Cadastrar(id, senha);
        if (Cadastrado) try { File.Delete(Pendente); } catch { }
        try { if (aberto != null) Directory.Delete(Path.GetDirectoryName(aberto), true); } catch { }
        InstalarAtualizador(); // por ultimo: se falhar, o acesso remoto ja esta pronto
        return id;
    }

    // PC que ja tem o MM Remoto: troca so o programa, com a mesma troca do atualizador (volta sozinha se falhar).
    // Nao mexe em ID, senha, configuracao nem cadastro.
    static string SoTrocar(Action<int> etapa)
    {
        SoTrocou = true;
        etapa(1);
        if (!InstalarAtualizador()) throw new Exception("O Atualizador MM não foi instalado. O MM Remoto continua como estava.");
        etapa(2);
        string pasta = ExtrairPacote(false);
        int r = 60;
        for (int i = 0; i < 20 && r == 60; i++) // 60 = o atualizador esta conferindo agora
        {
            r = Codigo(Atualizador, "--trocar-com \"" + pasta + "\"", 15 * 60000);
            if (r == 60) Thread.Sleep(15000);
        }
        etapa(3);
        try { Directory.Delete(pasta, true); } catch { }
        TrocaAdiada = r == 20;
        if (r != 0 && r != 10 && r != 20 && r != 30)
            throw new Exception("A versão nova não funcionou neste computador. O MM Remoto continua na versão anterior.");
        try { Atalhos.TrocarParaMarca(RdPath); } catch { }
        string id = Rd("--get-id").Trim();
        if (id.Length == 0 && r != 20) throw new Exception("Não foi possível ler o ID deste computador.");
        return id;
    }

    // O servico e criado depois da copia dos arquivos: sem ele, a copia pode ter parado no meio
    static bool Instalado
    {
        get
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Servico))
                return k != null && File.Exists(RdPath);
        }
    }

    // Existe enquanto a primeira instalacao deste PC nao chegou ao cadastro no servidor
    static string Pendente
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MM Remoto", "privado", "cadastro-pendente"); }
    }

    static string Atualizador { get { return Path.Combine(ProgramFiles, "Atualizador MM", "AtualizadorMM.exe"); } }

    static bool InstalarAtualizador()
    {
        try
        {
            string dir = PastaTemporaria();
            string exe = Path.Combine(dir, "AtualizadorMM.exe");
            Extrair("AtualizadorMM.exe", exe);
            int r = 60;
            for (int i = 0; i < 20 && r == 60; i++)
            {
                r = Codigo(exe, "--instalar todos", 120000);
                if (r == 60) Thread.Sleep(5000);
            }
            try { Directory.Delete(dir, true); } catch { }
            return r == 0;
        }
        catch { return false; }
    }

    static int Codigo(string exe, string args, int ms)
    {
        using (Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true }))
            return p.WaitForExit(ms) ? p.ExitCode : -1;
    }

    // Os comandos de configuracao falam com o servico por IPC; logo apos instalar ele ainda
    // pode estar subindo. Espera ate ele responder o ID (no maximo ~60 s).
    static void EsperarServico()
    {
        for (int i = 0; i < 30; i++)
        {
            if (Rd("--get-id").Trim().Length > 0) return;
            Thread.Sleep(2000);
        }
    }

    // No 1.5.x o servico so aceita a senha se responder em 1 s, e a falha e silenciosa.
    // Repete ate o programa confirmar com "Done!".
    static void DefinirSenha(string senha)
    {
        string ultimo = "";
        for (int i = 0; i < 10; i++)
        {
            ultimo = Rd("--password", senha).Trim();
            if (ultimo.Contains("Done")) return;
            Thread.Sleep(3000);
        }
        throw new Exception("A senha de acesso não foi aceita pelo programa"
            + (ultimo.Length > 0 ? ": " + ultimo : "."));
    }

    static byte[][] LerConfigAntiga()
    {
        string dir = PastaConfig("RustDesk");
        byte[][] r = new byte[2][];
        try { r[0] = File.ReadAllBytes(Path.Combine(dir, "RustDesk.toml")); } catch { }
        try { r[1] = File.ReadAllBytes(Path.Combine(dir, "RustDesk2.toml")); } catch { }
        return r[0] == null ? null : r;
    }

    static void RemoverRustDeskAntigo()
    {
        try
        {
            using (Process p = Process.Start(new ProcessStartInfo(RdAntigo, "--uninstall") { UseShellExecute = false, CreateNoWindow = true }))
                p.WaitForExit(90000);
            for (int i = 0; i < 30 && File.Exists(RdAntigo); i++) Thread.Sleep(2000);
        }
        catch { } // se falhar, o RustDesk antigo so continua instalado ao lado
    }

    // 20 caracteres aleatorios (sem 0/O/1/l/I para poder ser lida e digitada).
    static string GerarSenha()
    {
        const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        byte[] b = new byte[20];
        using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
        {
            StringBuilder sb = new StringBuilder();
            while (sb.Length < 20)
            {
                rng.GetBytes(b);
                foreach (byte x in b)
                    if (x < 256 - 256 % abc.Length && sb.Length < 20) sb.Append(abc[x % abc.Length]);
            }
            return sb.ToString();
        }
    }

    // Chave propria deste computador: so quem a tem pode trocar a senha dele no servidor.
    // Fica numa pasta que so Administradores e SYSTEM leem; reinstalar reaproveita a mesma chave.
    static string ChavePc()
    {
        string pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "MM Remoto", "privado");
        DirectoryInfo d = Directory.CreateDirectory(pasta);
        if ((d.Attributes & FileAttributes.ReparsePoint) != 0) throw new Exception("Pasta privada inválida.");
        DirectorySecurity ds = new DirectorySecurity();
        ds.SetAccessRuleProtection(true, false);
        foreach (WellKnownSidType sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        d.SetAccessControl(ds);
        string arq = Path.Combine(pasta, "chave-pc.txt");
        try
        {
            string c = File.ReadAllText(arq).Trim();
            if (Regex.IsMatch(c, "^[0-9a-f]{64}$")) return c;
        }
        catch { }
        byte[] b = new byte[32];
        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        string nova = BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        File.WriteAllText(arq, nova);
        return nova;
    }

    // "Instalar-MM-Remoto_portflex.exe" (ou "..._portflex (1).exe") -> "portflex"
    static string ClienteDoNome()
    {
        string n = Path.GetFileNameWithoutExtension(Application.ExecutablePath) ?? "";
        Match m = Regex.Match(n, "_([A-Za-z0-9-]{1,40})");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
    }

    static string Js(string v)
    {
        StringBuilder sb = new StringBuilder("\"");
        foreach (char c in v ?? "")
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    // Manda ID + senha + chave ao servidor da MM (HTTPS). Tenta por ~30 s.
    static bool Cadastrar(string id, string senha)
    {
        string chave;
        try { chave = ChavePc(); } catch { return false; }
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        string corpo = "{\"id\":" + Js(id.Replace(" ", "")) + ",\"senha\":" + Js(senha) + ",\"chave\":" + Js(chave)
            + ",\"cliente\":" + Js(ClienteDoNome()) + ",\"hostname\":" + Js(Environment.MachineName)
            + ",\"usuario\":" + Js(Environment.UserName) + "}";
        byte[] dados = Encoding.UTF8.GetBytes(corpo);
        for (int i = 0; i < 6; i++)
        {
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(ApiServer + "/api/mm/registrar");
                r.Method = "POST";
                r.ContentType = "application/json";
                r.Timeout = 15000;
                r.ContentLength = dados.Length;
                using (Stream s = r.GetRequestStream()) s.Write(dados, 0, dados.Length);
                using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
                    if (resp.StatusCode == HttpStatusCode.OK) return true;
            }
            catch (WebException e)
            {
                HttpWebResponse er = e.Response as HttpWebResponse;
                if (er != null && (int)er.StatusCode == 403) return false; // ID com outra chave: nao insiste
            }
            catch { }
            Thread.Sleep(5000);
        }
        return false;
    }

    // Pasta nova que so administrador grava: ninguem troca o programa entre extrair e executar
    static string PastaTemporaria()
    {
        DirectorySecurity ds = new DirectorySecurity();
        ds.SetAccessRuleProtection(true, false);
        foreach (WellKnownSidType sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        string dir = Path.Combine(Path.GetTempPath(), "mmremoto-setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir, ds);
        return dir;
    }

    static void Extrair(string recurso, string dest)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(recurso))
        {
            if (s == null) throw new Exception("Arquivo interno não encontrado.");
            using (FileStream f = File.Create(dest)) s.CopyTo(f);
        }
    }

    // aberto = programa pronto para instalar; senao, pacote e arquivo de versao assinado para o atualizador
    static string ExtrairPacote(bool aberto)
    {
        string dir = PastaTemporaria();
        string versao = Path.Combine(dir, "mm-remoto.txt"), zip = null;
        Extrair("mm-remoto.txt", versao);
        foreach (string l in File.ReadAllLines(versao))
            if (l.StartsWith("arquivo=")) zip = Path.Combine(dir, Path.GetFileName(l.Substring(8)));
        if (zip == null) throw new Exception("Arquivo interno não encontrado.");
        Extrair("pacote.zip", zip);
        if (!aberto) return dir;
        string programa = Path.Combine(dir, "programa");
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, programa);
        File.Delete(zip);
        return programa;
    }

    static string Rd(params string[] args)
    {
        StringBuilder sb = new StringBuilder();
        foreach (string a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append('"').Append(a.Replace("\"", "\\\"")).Append('"');
        }
        return Run(RdPath, sb.ToString());
    }

    static string Run(string file, string args)
    {
        ProcessStartInfo psi = new ProcessStartInfo(file, args);
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.CreateNoWindow = true;
        using (Process p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } }
            return o;
        }
    }
}

// Troca os atalhos "RustDesk" (area de trabalho e menu Iniciar) por "MM Remoto" com o icone da MM.
static class Atalhos
{
    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    // Pasta fora de "Program Files\RustDesk" para o icone sobreviver a atualizacoes do RustDesk.
    static string PastaMarca
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MM Remoto"); }
    }

    public static void TrocarParaMarca(string rdPath)
    {
        string icone = SalvarIcone(PastaMarca);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        string programas = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);

        // Area de trabalho publica e de cada usuario. "MMRemoto.lnk" e o atalho que o proprio
        // programa cria (nome interno sem espaco); "RustDesk.lnk" sobra de instalacoes antigas.
        string[] antigos = { "RustDesk.lnk", "MMRemoto.lnk" };
        string usuarios = Path.GetDirectoryName(Path.GetDirectoryName(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments))); // C:\Users\Public\Documents -> C:\Users
        foreach (string a in antigos)
        {
            ApagarSeExistir(Path.Combine(desktop, a));
            try
            {
                foreach (string u in Directory.GetDirectories(usuarios))
                    ApagarSeExistir(Path.Combine(u, "Desktop", a));
            }
            catch { }
        }
        Criar(Path.Combine(desktop, "MM Remoto.lnk"), rdPath, icone);

        // Menu Iniciar: o atalho principal vira "MM Remoto" (o de desinstalar continua na pasta MMRemoto)
        ApagarSeExistir(Path.Combine(programas, "RustDesk", "RustDesk.lnk"));
        ApagarSeExistir(Path.Combine(programas, "RustDesk.lnk"));
        ApagarSeExistir(Path.Combine(programas, "MMRemoto", "MMRemoto.lnk"));
        Criar(Path.Combine(programas, "MM Remoto.lnk"), rdPath, icone);

        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED: atualiza os icones na tela
    }

    public static string SalvarIcone(string pasta)
    {
        Directory.CreateDirectory(pasta);
        string dest = Path.Combine(pasta, "mm-remoto.ico");
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("mm-remoto.ico"))
        {
            if (s == null) throw new Exception("Icone interno nao encontrado.");
            using (FileStream f = File.Create(dest)) s.CopyTo(f);
        }
        return dest;
    }

    public static void Criar(string lnk, string alvo, string icone)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        try
        {
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            Type st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { alvo });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(alvo) });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icone + ",0" });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Acesso remoto da MM Assistência Técnica" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    static void ApagarSeExistir(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch { }
    }
}

class BotaoMarca : Button
{
    readonly Color fundo, hover;
    bool emCima;

    public BotaoMarca(string texto, Color fundo, Color hover, Color fonte)
    {
        this.fundo = fundo;
        this.hover = hover;
        Text = texto;
        ForeColor = fonte;
        Font = new Font("Segoe UI Semibold", 10.5f);
        Cursor = Cursors.Hand;
        Height = 40;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e) { emCima = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { emCima = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Marca.Janela);
        Color f = emCima ? hover : fundo;
        Marca.Redondo(e.Graphics, ClientRectangle, 8, f, fundo == Marca.Janela ? Marca.Linha : f);
        if (Focused && ShowFocusCues)
            Marca.Redondo(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), 5, f, ForeColor);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

// Numero, etapa ou barra com cantos redondos sobre a cor da janela.
class Redondo : Label
{
    public int Raio = 13;
    public Color Miolo = Marca.Fundo;
    public double Parte = 1;                 // barra de progresso: quanto esta cheia
    public Color Cheia = Marca.Laranja;

    public Redondo() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Marca.Janela);
        int raio = Math.Min(Raio, (Math.Min(Width, Height) - 1) / 2);
        Marca.Redondo(e.Graphics, ClientRectangle, raio, Miolo, Miolo);
        if (Parte < 1 || Text.Length == 0)
        {
            int w = (int)(Width * Parte);
            if (w > raio * 2) Marca.Redondo(e.Graphics, new Rectangle(0, 0, w, Height), raio, Cheia, Cheia);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

class JanelaInstalador : Form
{
    static readonly string[] Etapas =
    {
        "Instalando o programa",
        "Conectando ao servidor da MM",
        "Configurando o acesso seguro",
        "Finalizando",
    };

    readonly bool preview;
    readonly Label titulo, subtitulo, rodape;
    readonly Redondo[] marcadores = new Redondo[4];
    readonly Label[] textos = new Label[4];
    readonly Panel painelEtapas, painelId;
    readonly Redondo barra, idValor;
    readonly Label idRotulo, idDica, erroTexto;
    readonly Button copiar, fechar;
    int etapaAtual = -1;
    bool rodando;
    public bool SoVisual; // usado pelo --snapshot: abre a janela sem rodar nada

    public JanelaInstalador(bool preview)
    {
        this.preview = preview;
        Text = Marca.Nome + " - MM Assistência Técnica";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Marca.Janela;
        Font = new Font("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(480, 470);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // Faixa azul + laranja no topo (mesma da pagina de download)
        Panel faixa = new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Marca.Azul };
        faixa.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 160, BackColor = Marca.Laranja });

        PictureBox logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(140, 26, 200, 76) };
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Marca.Escuro ? "logo-escuro.png" : "logo.png"))
            if (s != null) logo.Image = Image.FromStream(s);

        titulo = new Label
        {
            Text = "Instalando o acesso remoto",
            Font = new Font("Segoe UI Semibold", 15f),
            ForeColor = Marca.Titulo,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(20, 116, 440, 32),
        };
        subtitulo = new Label
        {
            Text = "Aguarde, isso leva cerca de um minuto.",
            ForeColor = Marca.Suave,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(20, 148, 440, 24),
        };

        // Barra de progresso propria (a do Windows nao aceita cor)
        barra = new Redondo { Bounds = new Rectangle(60, 188, 360, 8), Raio = 4, Parte = 0 };

        painelEtapas = new Panel { Bounds = new Rectangle(60, 214, 360, 150) };
        for (int i = 0; i < Etapas.Length; i++)
        {
            marcadores[i] = new Redondo
            {
                Text = (i + 1).ToString(),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Marca.Suave,
                Bounds = new Rectangle(0, i * 36, 26, 26),
            };
            textos[i] = new Label
            {
                Text = Etapas[i],
                ForeColor = Marca.Suave,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(38, i * 36, 320, 26),
            };
            painelEtapas.Controls.Add(marcadores[i]);
            painelEtapas.Controls.Add(textos[i]);
        }

        // Tela final com o ID
        painelId = new Panel { Bounds = new Rectangle(40, 186, 400, 180), Visible = false };
        idRotulo = new Label
        {
            Text = "ID deste computador",
            ForeColor = Marca.Suave,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(0, 0, 400, 22),
        };
        idValor = new Redondo
        {
            Font = new Font("Segoe UI", 30f, FontStyle.Bold),
            ForeColor = Marca.Destaque,
            Raio = 10,
            Bounds = new Rectangle(40, 28, 320, 70),
        };
        idDica = new Label
        {
            Text = "Informe este número ao técnico da MM.",
            ForeColor = Marca.Texto,
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(0, 106, 400, 22),
        };
        erroTexto = new Label
        {
            ForeColor = Marca.Texto,
            TextAlign = ContentAlignment.TopCenter,
            Bounds = new Rectangle(0, 0, 400, 130),
            Visible = false,
        };
        painelId.Controls.AddRange(new Control[] { idRotulo, idValor, idDica, erroTexto });

        copiar = new BotaoMarca("Copiar ID", Marca.Laranja, Marca.LaranjaEscuro, Color.White) { Bounds = new Rectangle(60, 382, 172, 40), Visible = false };
        fechar = new BotaoMarca("Fechar", Marca.Janela, Marca.Fundo, Marca.Destaque) { Bounds = new Rectangle(248, 382, 172, 40), Visible = false };
        copiar.Click += delegate
        {
            try { Clipboard.SetText(idValor.Text); copiar.Text = "ID copiado ✓"; } catch { }
        };
        fechar.Click += delegate { Close(); };

        rodape = new Label
        {
            Text = "Dúvidas? WhatsApp " + Marca.WhatsApp + "  ·  mmassistencia.com.br",
            ForeColor = Marca.Suave,
            Font = new Font("Segoe UI", 8.5f),
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Bottom,
            Height = 34,
            BackColor = Marca.Painel,
        };

        Controls.AddRange(new Control[] { faixa, logo, titulo, subtitulo, barra, painelEtapas, painelId, copiar, fechar, rodape });

        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (rodando && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Aguarde a instalação terminar.", Marca.Nome, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr h, int atributo, ref int valor, int tamanho);

    // Barra do titulo escura no tema escuro (20 no Windows atual, 19 nos Windows 10 antigos)
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!Marca.Escuro) return;
        int sim = 1;
        try { if (DwmSetWindowAttribute(Handle, 20, ref sim, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref sim, 4); } catch { }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (SoVisual) return;
        rodando = true;
        Thread t = new Thread(Trabalhar) { IsBackground = true };
        t.Start();
    }

    void Trabalhar()
    {
        try
        {
            string id;
            if (preview)
            {
                for (int i = 0; i < 4; i++) { Ui(i, MostrarEtapa); Thread.Sleep(1200); }
                id = "123 456 789";
            }
            else
            {
                id = Instalacao.Executar(delegate(int i) { Ui(i, MostrarEtapa); });
            }
            BeginInvoke((Action)delegate { MostrarPronto(id); });
        }
        catch (Exception ex)
        {
            string msg = ex.Message;
            BeginInvoke((Action)delegate { MostrarErro(msg); });
        }
    }

    void Ui(int i, Action<int> a) { Invoke(a, i); }

    public void MostrarEtapa(int i)
    {
        for (int j = 0; j < Etapas.Length; j++)
        {
            bool feita = j < i, atual = j == i;
            marcadores[j].Text = feita ? "✓" : (j + 1).ToString();
            marcadores[j].Miolo = feita ? Marca.Verde : atual ? Marca.Laranja : Marca.Fundo;
            marcadores[j].ForeColor = feita || atual ? Color.White : Marca.Suave;
            textos[j].ForeColor = atual ? Marca.Texto : Marca.Suave;
            textos[j].Font = new Font(atual ? "Segoe UI Semibold" : "Segoe UI", 10f);
            textos[j].Text = Etapas[j] + (atual ? "..." : "");
            marcadores[j].Invalidate();
        }
        etapaAtual = i;
        barra.Parte = (i + 0.5) / Etapas.Length;
        barra.Invalidate();
    }

    public void MostrarPronto(string id)
    {
        rodando = false;
        barra.Parte = 1;
        barra.Cheia = Marca.Verde;
        barra.Invalidate();
        titulo.Text = Instalacao.SoTrocou && !Instalacao.TrocaAdiada ? "Pronto! MM Remoto atualizado" : "Pronto! Acesso remoto instalado";
        subtitulo.Text = Instalacao.TrocaAdiada ? "A atualização termina sozinha depois do atendimento."
            : Instalacao.SoTrocou || Instalacao.Cadastrado ? "A MM já pode atender este computador."
            : "A MM não foi avisada. Abra o instalador de novo.";
        painelEtapas.Visible = false;
        painelId.Visible = true;
        idValor.Text = id;
        copiar.Visible = fechar.Visible = true;
        AcceptButton = copiar;
    }

    public void MostrarErro(string msg)
    {
        rodando = false;
        barra.Cheia = Marca.Erro;
        barra.Invalidate();
        titulo.Text = "Não foi possível concluir";
        titulo.ForeColor = Marca.Erro;
        subtitulo.Text = etapaAtual >= 0 ? "Parou em: " + Etapas[etapaAtual] : "";
        painelEtapas.Visible = false;
        painelId.Visible = true;
        idRotulo.Visible = idValor.Visible = idDica.Visible = false;
        erroTexto.Text = msg + "\r\n\r\nTente abrir o instalador de novo. Se o erro continuar, chame a MM no WhatsApp " + Marca.WhatsApp + ".";
        erroTexto.Visible = true;
        fechar.Visible = true;
        fechar.Left = (ClientSize.Width - fechar.Width) / 2;
    }
}

static class Programa
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length >= 2 && args[0] == "--snapshot")
        {
            Snapshot(args[1]);
            return 0;
        }
        if (args.Length >= 3 && args[0] == "--teste-atalho") // --teste-atalho <pasta> <alvo.exe>
        {
            Atalhos.Criar(Path.Combine(args[1], "MM Remoto.lnk"), args[2], Atalhos.SalvarIcone(args[1]));
            return 0;
        }

        if (args.Length > 0 && args[0] == "--silencioso") // mesmo caminho da janela, sem janela
        {
            try { Instalacao.Executar(delegate(int i) { }); return Instalacao.TrocaAdiada ? 20 : Instalacao.SoTrocou || Instalacao.Cadastrado ? 0 : 2; }
            catch (Exception) { return 1; }
        }

        Application.Run(new JanelaInstalador(args.Length > 0 && args[0] == "--preview"));
        return 0;
    }

    // Gera imagens das telas para conferir o visual sem instalar nada.
    static void Snapshot(string pasta)
    {
        Directory.CreateDirectory(pasta);
        string[] nomes = { "1-instalando", "2-pronto", "3-erro" };
        for (int n = 0; n < 3; n++)
        {
            using (JanelaInstalador f = new JanelaInstalador(true))
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-3000, -3000);
                f.ShowInTaskbar = false;
                f.SoVisual = true;
                f.Show();
                if (n == 0) f.MostrarEtapa(1);
                if (n == 1) Instalacao.Cadastrado = true; // so na foto
                if (n == 1) f.MostrarPronto("123 456 789");
                if (n == 2) { f.MostrarEtapa(1); f.MostrarErro("A instalação não terminou em 2 minutos."); }
                Application.DoEvents();
                using (Bitmap b = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
                    b.Save(Path.Combine(pasta, nomes[n] + ".png"));
                }
            }
        }
    }
}
