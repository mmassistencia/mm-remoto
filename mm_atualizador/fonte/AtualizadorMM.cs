// Atualizador MM: chamado pelo Agendador de Tarefas a cada 6 horas. Confere, faz o que precisa e encerra.
// Desenho: _TROCA_GERVASIO_CLAUDE\respostas\0003-atualizador-mm-desenho.md
// C# 5 (.NET 4 do Windows), sem biblioteca extra. TESTE = versao so para maquina descartavel.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Atualizador MM")]
[assembly: AssemblyCompany("MM Assistencia Tecnica")]
[assembly: AssemblyProduct("Atualizador MM")]

// Resultado de cada execucao (codigo de saida).
static class Fim
{
    public const int Ok = 0, NadaAFazer = 10, Adiado = 20, SemRede = 30, Recusado = 40, Falhou = 50, Voltou = 51, Ocupado = 60, SemPermissao = 70;
}

class Recusa : Exception { public Recusa(string m) : base(m) { } }     // arquivo de versao ou pacote que nao vale
class SemRede : Exception { public SemRede(string m) : base(m) { } }

static class Cfg
{
    public static readonly string Endereco, Conexao;
    public static readonly int SerieAtualizador;
    public static readonly byte[][] Chaves;

    public static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static readonly string Pasta = Path.Combine(ProgramFiles, "Atualizador MM");
    public static readonly string Exe = Path.Combine(Pasta, "AtualizadorMM.exe");
    public static readonly string ExeAnterior = Path.Combine(Pasta, "AtualizadorMM.anterior.exe");
    public static readonly string ExeVelho = Path.Combine(Pasta, "AtualizadorMM.velho.exe");
    public static readonly string Dados = Path.Combine(Pasta, "dados");
    public static readonly string Privado = Path.Combine(Dados, "privado");

    static Cfg()
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        using (StreamReader r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("config.txt")))
            for (string l; (l = r.ReadLine()) != null; )
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
        Endereco = d["endereco"];
        Conexao = d["conexao"];
        SerieAtualizador = int.Parse(d["serie"], CultureInfo.InvariantCulture);
        // Duas chaves publicas: a de uso e a reserva guardada fora do PC
        Chaves = new[] { Convert.FromBase64String(d["chave1"]), Convert.FromBase64String(d["chave2"]) };
        if (!Endereco.StartsWith("https://", StringComparison.Ordinal) || !Endereco.EndsWith("/", StringComparison.Ordinal))
            throw new Exception("endereco invalido");
    }
}

// Registro local: ate 200 KB (dois arquivos de 100). Nunca recebe senha, chave, ID ou nome de cliente.
static class Reg
{
    static string Arq { get { return Path.Combine(Cfg.Dados, "registro.txt"); } }

    public static void Diz(string t)
    {
        try
        {
            FileInfo f = new FileInfo(Arq);
            if (f.Exists && f.Length > 98 * 1024)
            {
                string velho = Path.Combine(Cfg.Dados, "registro.1.txt");
                File.Delete(velho);
                File.Move(Arq, velho);
            }
            t = t.Replace("\r", " ").Replace("\n", " ");
            if (t.Length > 400) t = t.Substring(0, 400);
            File.AppendAllText(Arq, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + t + "\r\n");
        }
        catch { }
    }
}

// O que precisa sobreviver a uma queda de energia. Cada gravacao vai ate o disco antes de seguir.
class Estado
{
    readonly Dictionary<string, string> d = new Dictionary<string, string>();
    static string Arq { get { return Path.Combine(Cfg.Dados, "estado.txt"); } }

    public static Estado Ler()
    {
        Estado e = new Estado();
        if (File.Exists(Arq))
            foreach (string l in File.ReadAllLines(Arq))
            {
                int i = l.IndexOf('=');
                if (i > 0) e.d[l.Substring(0, i)] = l.Substring(i + 1);
            }
        return e;
    }

    public string this[string k]
    {
        get { string v; return d.TryGetValue(k, out v) ? v : ""; }
        set { if (string.IsNullOrEmpty(value)) d.Remove(k); else d[k] = value.Replace("\r", "").Replace("\n", ""); }
    }

    public long Num(string k)
    {
        long n;
        return long.TryParse(this[k], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
    }

    public void Gravar()
    {
        StringBuilder s = new StringBuilder();
        foreach (KeyValuePair<string, string> p in d) s.Append(p.Key).Append('=').Append(p.Value).Append("\r\n");
        byte[] b = Encoding.UTF8.GetBytes(s.ToString());
        string tmp = Arq + ".tmp";
        using (FileStream f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            f.Write(b, 0, b.Length);
            f.Flush(true);
        }
        Win.Mover(tmp, Arq, true);
    }

    public void Passo(string p) { this["passo"] = p; Gravar(); }
}

// Arquivo de versao: "MM1 <assinatura>\n" + linhas chave=valor. A assinatura cobre todo o resto.
class Manifesto
{
    public string Produto, Versao, Arquivo, Sha256, Etapa, Resumo;
    public long Numero, Tamanho;
    public int Serie, Parte;
    public bool Segurar;
    public List<int> Recusar = new List<int>();
    public DateTime Emitido, ValeAte;

    public static Manifesto Abrir(byte[] bruto, string produto)
    {
        if (bruto.Length > 8192) throw new Recusa("arquivo de versao grande demais");
        int nl = Array.IndexOf(bruto, (byte)'\n');
        if (nl < 5) throw new Recusa("arquivo de versao sem assinatura");
        string topo = Encoding.ASCII.GetString(bruto, 0, nl).TrimEnd('\r');
        if (!topo.StartsWith("MM1 ", StringComparison.Ordinal)) throw new Recusa("arquivo de versao de outro formato");
        byte[] corpo = new byte[bruto.Length - nl - 1];
        Buffer.BlockCopy(bruto, nl + 1, corpo, 0, corpo.Length);
        byte[] ass;
        try { ass = Convert.FromBase64String(topo.Substring(4)); }
        catch (FormatException) { throw new Recusa("assinatura ilegivel"); }
        bool vale = false;
        foreach (byte[] c in Cfg.Chaves) vale |= Confere(c, corpo, ass);
        if (!vale) throw new Recusa("assinatura nao confere");

        // So depois da assinatura o conteudo e lido
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (string l in Encoding.UTF8.GetString(corpo).Split('\n'))
        {
            string t = l.TrimEnd('\r');
            if (t.Length == 0) continue;
            int i = t.IndexOf('=');
            if (i < 1 || d.ContainsKey(t.Substring(0, i))) throw new Recusa("arquivo de versao malformado");
            d[t.Substring(0, i)] = t.Substring(i + 1);
        }
        Manifesto m = new Manifesto();
        try
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            m.Produto = d["produto"];
            m.Numero = long.Parse(d["numero"], NumberStyles.None, ci);
            m.Serie = int.Parse(d["serie"], NumberStyles.None, ci);
            m.Versao = d["versao"];
            m.Arquivo = d["arquivo"];
            m.Tamanho = long.Parse(d["tamanho"], NumberStyles.None, ci);
            m.Sha256 = d["sha256"];
            m.Etapa = d["etapa"];
            m.Parte = int.Parse(d["parte"], NumberStyles.None, ci);
            m.Segurar = d["segurar"] == "1";
            foreach (string s in d["recusar"].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                m.Recusar.Add(int.Parse(s, NumberStyles.None, ci));
            DateTimeStyles u = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
            m.Emitido = DateTime.ParseExact(d["emitido"], "yyyy-MM-dd'T'HH:mm:ss'Z'", ci, u);
            m.ValeAte = DateTime.ParseExact(d["vale_ate"], "yyyy-MM-dd'T'HH:mm:ss'Z'", ci, u);
        }
        catch (KeyNotFoundException) { throw new Recusa("arquivo de versao incompleto"); }
        catch (FormatException) { throw new Recusa("arquivo de versao malformado"); }
        catch (OverflowException) { throw new Recusa("arquivo de versao malformado"); }
        if (m.Produto != produto) throw new Recusa("arquivo de versao de outro produto");
        if (!Regex.IsMatch(m.Arquivo, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z") || m.Arquivo.Contains(".."))
            throw new Recusa("nome de pacote nao permitido");
        if (!Regex.IsMatch(m.Sha256, @"\A[0-9a-f]{64}\z")) throw new Recusa("soma malformada");
        if (!Regex.IsMatch(m.Versao, @"\A[0-9.]{1,20}\z")) throw new Recusa("versao malformada");
        if (m.Tamanho < 1 || m.Tamanho > 200L * 1024 * 1024) throw new Recusa("tamanho fora do limite");
        if (m.Etapa != "teste" && m.Etapa != "piloto" && m.Etapa != "todos") throw new Recusa("etapa desconhecida");
        if (m.Serie < 1 || m.Parte > 100) throw new Recusa("arquivo de versao malformado");
        m.Resumo = Win.Hex(corpo);
        return m;
    }

    static bool Confere(byte[] chave, byte[] corpo, byte[] ass)
    {
        try
        {
            using (CngKey k = CngKey.Import(chave, CngKeyBlobFormat.EccPublicBlob))
            using (ECDsaCng e = new ECDsaCng(k))
            {
                e.HashAlgorithm = CngAlgorithm.Sha256;
                return ass.Length == 64 && e.VerifyData(corpo, ass);
            }
        }
        catch (CryptographicException) { return false; }
    }

    // Numero antigo, ou o mesmo numero com outro conteudo, e repeticao
    public void ConferirPrazoEOrdem(Estado st)
    {
        DateTime agora = DateTime.UtcNow;
        if (agora > ValeAte) throw new Recusa("arquivo de versao vencido");
        if (Emitido > agora.AddDays(1)) throw new Recusa("arquivo de versao com data no futuro");
        long ult = st.Num("num." + Produto);
        if (Numero < ult || (Numero == ult && st["resumo." + Produto] != Resumo))
            throw new Recusa("arquivo de versao mais antigo que o ultimo visto");
        if (Numero > ult)
        {
            st["num." + Produto] = Numero.ToString(CultureInfo.InvariantCulture);
            st["resumo." + Produto] = Resumo;
            st.Gravar();
        }
    }

    // "teste" recebe primeiro, depois "piloto", depois "todos". A porcentagem vale para quem e da etapa atual.
    public bool ServePara(Estado st)
    {
        string canal = st["canal"];
        int pc = canal == "teste" ? 0 : canal == "piloto" ? 1 : 2;
        int et = Etapa == "teste" ? 0 : Etapa == "piloto" ? 1 : 2;
        if (pc > et) return false;
        return pc < et || st.Num("sorteio") < Parte;
    }
}

static class Rede
{
    const int MaxPorSegundo = 1024 * 1024;

    static HttpWebRequest Pedido(string nome)
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(Cfg.Endereco + nome);
        r.AllowAutoRedirect = false;
        r.Proxy = null; // procurar proxy pode levar varios segundos; o MM Remoto tambem fala direto
        r.UserAgent = "AtualizadorMM";
        r.Timeout = 15000;
        r.ReadWriteTimeout = 30000;
        r.KeepAlive = false;
        return r;
    }

    public static byte[] ArquivoDeVersao(string nome)
    {
        try
        {
            using (HttpWebResponse resp = (HttpWebResponse)Pedido(nome).GetResponse())
            {
                if (resp.StatusCode != HttpStatusCode.OK) throw new Recusa("servidor respondeu " + (int)resp.StatusCode);
                using (Stream s = resp.GetResponseStream())
                using (MemoryStream m = new MemoryStream())
                {
                    byte[] b = new byte[4096];
                    for (int n; (n = s.Read(b, 0, b.Length)) > 0; )
                    {
                        m.Write(b, 0, n);
                        if (m.Length > 8192) throw new Recusa("arquivo de versao grande demais");
                    }
                    return m.ToArray();
                }
            }
        }
        catch (WebException e)
        {
            HttpWebResponse er = e.Response as HttpWebResponse;
            if (er != null && er.StatusCode == HttpStatusCode.NotFound) return null; // retirado do servidor: nada a fazer
            throw new SemRede("sem resposta do servidor (" + e.Status + ")");
        }
        catch (IOException) { throw new SemRede("conexao caiu"); }
    }

    // Continua de onde parou. Devolve o pacote completo e conferido, na pasta protegida.
    public static string Pacote(Manifesto m, Stopwatch relogio)
    {
        string pronto = Path.Combine(Cfg.Dados, "pacote-" + m.Sha256.Substring(0, 16) + ".zip");
        string parcial = pronto + ".parcial";
        foreach (string f in Directory.GetFiles(Cfg.Dados, "pacote-*"))
            if (f != pronto && f != parcial) Win.Apagar(f);
        if (File.Exists(pronto))
        {
            if (Confere(pronto, m)) { Reg.Diz("pacote ja estava completo, sem baixar de novo"); return pronto; }
            Win.Apagar(pronto);
        }
        long tem = File.Exists(parcial) ? new FileInfo(parcial).Length : 0;
        if (tem > m.Tamanho) { Win.Apagar(parcial); tem = 0; }
        if (tem < m.Tamanho)
        {
            Reg.Diz(tem == 0 ? "baixando a serie " + m.Serie : "continuando o download em " + (100 * tem / m.Tamanho) + "%");
            try { Baixar(m, parcial, tem, relogio); }
            catch (WebException e) { throw new SemRede("download parou (" + e.Status + ")"); }
            catch (IOException e)
            {
                if (Win.DiscoCheio(e)) throw new Recusa("disco cheio durante o download");
                throw new SemRede("download parou");
            }
        }
        if (!Confere(parcial, m)) { Win.Apagar(parcial); throw new Recusa("pacote nao confere com a soma assinada"); }
        Win.Mover(parcial, pronto, true);
        return pronto;
    }

    static void Baixar(Manifesto m, string parcial, long tem, Stopwatch relogio)
    {
        HttpWebRequest r = Pedido(m.Arquivo);
        if (tem > 0) r.AddRange(tem);
        using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
        {
            if (resp.StatusCode == HttpStatusCode.PartialContent && tem > 0)
            {
                string faixa = resp.Headers["Content-Range"] ?? "";
                if (!faixa.StartsWith("bytes " + tem.ToString(CultureInfo.InvariantCulture) + "-", StringComparison.Ordinal))
                    throw new Recusa("servidor devolveu outro pedaco");
            }
            else if (resp.StatusCode == HttpStatusCode.OK) tem = 0;
            else throw new Recusa("servidor respondeu " + (int)resp.StatusCode);
            using (Stream s = resp.GetResponseStream())
            using (FileStream f = new FileStream(parcial, tem > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write))
            {
                byte[] b = new byte[64 * 1024];
                long baixados = 0;
                Stopwatch t = Stopwatch.StartNew();
                while (tem + baixados < m.Tamanho)
                {
                    int n = s.Read(b, 0, (int)Math.Min(b.Length, m.Tamanho - tem - baixados));
                    if (n <= 0) throw new IOException("fim antes da hora");
                    f.Write(b, 0, n);
                    baixados += n;
                    if (tem + baixados > m.Tamanho / 2) Teste.Aqui("baixando");
                    long devia = baixados * 1000 / MaxPorSegundo;
                    if (devia > t.ElapsedMilliseconds) Thread.Sleep((int)(devia - t.ElapsedMilliseconds));
                    // Sobra tempo para a troca antes do limite de 1 h da tarefa
                    if (relogio.Elapsed.TotalMinutes > 40) throw new SemRede("internet lenta: continua na proxima vez");
                }
                f.Flush(true);
            }
        }
    }

    public static bool Confere(string arq, Manifesto m)
    {
        if (new FileInfo(arq).Length != m.Tamanho) return false;
        using (FileStream f = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (SHA256 s = SHA256.Create())
            return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant() == m.Sha256;
    }

    // Pergunta ao servidor de conexao se este ID aparece ligado, como o catalogo do MM Remoto faz.
    // true = aparece; false = o servidor respondeu que nao; null = nao deu para perguntar.
    public static bool? Visivel(string id)
    {
        string alvo = MMRemoto.Rodar(MMRemoto.Exe, "--option custom-rendezvous-server", 15000);
        if (!Regex.IsMatch(alvo, @"\A[A-Za-z0-9.-]+(:\d+)?\z")) alvo = Cfg.Conexao;
        string[] p = alvo.Split(':');
        int porta = p.Length > 1 ? int.Parse(p[1], CultureInfo.InvariantCulture) : 21116;
        try
        {
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult ar = c.BeginConnect(p[0], porta - 1, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000)) return null;
                c.EndConnect(ar);
                c.ReceiveTimeout = c.SendTimeout = 5000;
                NetworkStream s = c.GetStream();
                byte[] i = Encoding.ASCII.GetBytes(id);
                MemoryStream q = new MemoryStream();          // OnlineRequest { id = 1, peers = 2 }
                q.WriteByte(0x0A); q.WriteByte((byte)i.Length); q.Write(i, 0, i.Length);
                q.WriteByte(0x12); q.WriteByte((byte)i.Length); q.Write(i, 0, i.Length);
                byte[] dentro = q.ToArray();
                byte[] env = new byte[dentro.Length + 4];     // quadro + RendezvousMessage.online_request = 23
                env[0] = (byte)((dentro.Length + 3) << 2);
                env[1] = 0xBA; env[2] = 0x01; env[3] = (byte)dentro.Length;
                Buffer.BlockCopy(dentro, 0, env, 4, dentro.Length);
                s.Write(env, 0, env.Length);
                for (int volta = 0; volta < 3; volta++)
                {
                    byte[] msg = Quadro(s);
                    // RendezvousMessage.online_response = 24 { states = 1 }
                    if (msg.Length >= 6 && msg[0] == 0xC2 && msg[1] == 0x01 && msg[3] == 0x0A && msg[4] >= 1)
                        return (msg[5] & 0x80) != 0;
                    if (msg.Length == 3 && msg[0] == 0xC2 && msg[1] == 0x01) return false;
                }
                return null;
            }
        }
        catch (SocketException) { return null; }
        catch (IOException) { return null; }
    }

    static byte[] Quadro(Stream s)
    {
        int b0 = s.ReadByte();
        if (b0 < 0) throw new IOException();
        int extra = b0 & 3, n = b0;
        for (int k = 1; k <= extra; k++)
        {
            int x = s.ReadByte();
            if (x < 0) throw new IOException();
            n |= x << (8 * k);
        }
        n >>= 2;
        if (n < 0 || n > 65536) throw new IOException();
        byte[] m = new byte[n];
        for (int lido = 0; lido < n; )
        {
            int x = s.Read(m, lido, n - lido);
            if (x <= 0) throw new IOException();
            lido += x;
        }
        return m;
    }
}

// Tudo o que mexe no MM Remoto instalado.
static class MMRemoto
{
    public const string Servico = "MMRemoto";
    const string ChaveRegistro = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MMRemoto";
    public static readonly string Atual = Path.Combine(Cfg.ProgramFiles, "MMRemoto");
    public static readonly string Nova = Atual + ".nova";
    public static readonly string Anterior = Atual + ".anterior";
    static readonly string Ruim = Atual + ".ruim";
    public static readonly string Exe = Path.Combine(Atual, "MMRemoto.exe");
    // Criados pela instalacao, fora do pacote
    static readonly string[] Extras = { "Uninstall MMRemoto.lnk", "RuntimeBroker_rustdesk.exe" };

    public static bool Instalado { get { return File.Exists(Exe); } }

    public static bool NoRegistro
    {
        get
        {
            using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey k = b.OpenSubKey(ChaveRegistro)) return k != null;
        }
    }

    public static int Serie(string pasta) // 0 = versoes de antes do numero de serie
    {
        try
        {
            int n;
            return int.TryParse(File.ReadAllText(Path.Combine(pasta, @"data\flutter_assets\assets\mm_serie.txt")).Trim(),
                NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
        catch (IOException) { return 0; }
    }

    public static string Rodar(string exe, string args, int ms)
    {
        try
        {
            ProcessStartInfo i = new ProcessStartInfo(exe, args);
            i.UseShellExecute = false;
            i.CreateNoWindow = true;
            i.RedirectStandardOutput = true;
            i.WorkingDirectory = Path.GetDirectoryName(exe);
            using (Process p = Process.Start(i))
            {
                StringBuilder s = new StringBuilder();
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) lock (s) s.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return ""; }
                p.WaitForExit(2000);
                Thread.Sleep(100);
                lock (s) return s.ToString().Trim();
            }
        }
        catch (System.ComponentModel.Win32Exception) { return ""; }
        catch (InvalidOperationException) { return ""; }
    }

    public static string Id()
    {
        for (int i = 0; i < 5; i++)
        {
            string id = Rodar(Exe, "--get-id", 15000).Replace(" ", "");
            if (Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{6,32}\z")) return id;
            Thread.Sleep(2000);
        }
        return "";
    }

    // ---- processos ----
    static List<KeyValuePair<Process, string>> Processos(string pasta)
    {
        List<KeyValuePair<Process, string>> r = new List<KeyValuePair<Process, string>>();
        foreach (Process p in Process.GetProcesses())
        {
            string c = Win.CaminhoDe(p.Id);
            if (c != null && c.StartsWith(pasta + "\\", StringComparison.OrdinalIgnoreCase))
                r.Add(new KeyValuePair<Process, string>(p, Win.LinhaDeComando(p.Id)));
            else p.Dispose();
        }
        return r;
    }

    static bool Tem(string linha, string arg) { return (" " + linha + " ").Contains(" " + arg + " "); }

    // O MM Remoto abre um processo "--cm" enquanto ha alguem conectado neste PC
    public static bool EmAtendimento()
    {
        foreach (KeyValuePair<Process, string> p in Processos(Atual))
            if (Tem(p.Value, "--cm") || Tem(p.Value, "--cm-no-ui")) return true;
        return false;
    }

    // Janela do programa aberta: alguem esta usando, inclusive o tecnico acessando outro PC
    public static bool JanelaAberta()
    {
        foreach (KeyValuePair<Process, string> p in Processos(Atual))
            if (p.Key.SessionId != 0 && !Tem(p.Value, "--server") && !Tem(p.Value, "--service") && !Tem(p.Value, "--tray")
                && p.Key.ProcessName.Equals("MMRemoto", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static List<int> SessoesComIcone()
    {
        List<int> r = new List<int>();
        foreach (KeyValuePair<Process, string> p in Processos(Atual))
            if (Tem(p.Value, "--tray") && !r.Contains(p.Key.SessionId)) r.Add(p.Key.SessionId);
        return r;
    }

    // ---- servico ----
    public static bool ServicoLigado()
    {
        int pid;
        return Win.EstadoServico(Servico, out pid) == 4;
    }

    static void Parar()
    {
        try
        {
            using (ServiceController s = new ServiceController(Servico))
            {
                if (s.Status != ServiceControllerStatus.Stopped)
                {
                    if (s.Status != ServiceControllerStatus.StopPending) s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ServiceProcess.TimeoutException) { }
        for (int i = 0; i < 5; i++)
        {
            List<KeyValuePair<Process, string>> l = Processos(Atual);
            if (l.Count == 0) return;
            foreach (KeyValuePair<Process, string> p in l)
                try { p.Key.Kill(); p.Key.WaitForExit(3000); } catch { }
        }
    }

    static bool Subir()
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using (ServiceController s = new ServiceController(Servico))
                {
                    if (s.Status == ServiceControllerStatus.StopPending) s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                    s.Refresh();
                    if (s.Status == ServiceControllerStatus.Stopped) s.Start();
                    s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                    return true;
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ServiceProcess.TimeoutException) { }
            Thread.Sleep(1000);
        }
        return false;
    }

    // ---- preparar a pasta nova ----
    public static void Preparar(string zip, Manifesto m)
    {
        ApagarPasta(Nova);
        if (Directory.Exists(Nova)) throw new Recusa("nao foi possivel limpar a pasta nova");
        Directory.CreateDirectory(Nova);
        Dictionary<string, string> somas = new Dictionary<string, string>();
        try
        {
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                long total = 0;
                foreach (ZipArchiveEntry e in z.Entries) total += e.Length;
                if (total > 600L * 1024 * 1024 || z.Entries.Count > 5000) throw new Recusa("pacote grande demais");
                if (Win.Livre(Cfg.ProgramFiles) < total + 100L * 1024 * 1024) throw new Recusa("disco cheio: sem espaco para a pasta nova");
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    string nome = e.FullName.Replace('/', '\\');
                    if (nome.EndsWith("\\", StringComparison.Ordinal)) continue;
                    string dest = Path.GetFullPath(Path.Combine(Nova, nome));
                    if (nome.Contains(":") || !dest.StartsWith(Nova + "\\", StringComparison.OrdinalIgnoreCase))
                        throw new Recusa("pacote com caminho nao permitido");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (Stream s = e.Open())
                    using (FileStream f = new FileStream(dest, FileMode.CreateNew, FileAccess.Write))
                    using (SHA256 h = SHA256.Create())
                    {
                        byte[] b = new byte[81920];
                        for (int n; (n = s.Read(b, 0, b.Length)) > 0; ) { f.Write(b, 0, n); h.TransformBlock(b, 0, n, null, 0); }
                        h.TransformFinalBlock(b, 0, 0);
                        f.Flush(true);
                        somas[dest] = Convert.ToBase64String(h.Hash);
                    }
                }
            }
        }
        catch (InvalidDataException) { throw new Recusa("pacote ilegivel"); }
        catch (IOException e)
        {
            ApagarPasta(Nova);
            throw new Recusa(Win.DiscoCheio(e) ? "disco cheio ao montar a pasta nova" : "nao foi possivel montar a pasta nova");
        }
        Teste.Aqui("montando");
        // O antivirus pode ter apagado ou alterado algo depois de gravado
        foreach (KeyValuePair<string, string> p in somas)
        {
            string agora;
            try
            {
                using (FileStream f = new FileStream(p.Key, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (SHA256 h = SHA256.Create()) agora = Convert.ToBase64String(h.ComputeHash(f));
            }
            catch (IOException) { agora = ""; }
            catch (UnauthorizedAccessException) { agora = ""; }
            if (agora != p.Value) throw new Recusa("arquivo da pasta nova sumiu ou mudou (antivirus?)");
        }
        if (Serie(Nova) != m.Serie) throw new Recusa("a serie do pacote nao e a anunciada");
        foreach (string x in Extras)
        {
            string de = Path.Combine(Atual, x), para = Path.Combine(Nova, x);
            if (File.Exists(de) && !File.Exists(para)) File.Copy(de, para);
        }
        // Programa que nem abre e descoberto aqui, sem tirar o MM Remoto do ar
        if (Rodar(Path.Combine(Nova, "MMRemoto.exe"), "--version", 20000) != m.Versao)
            throw new Recusa("a versao nova nao abre neste PC");
    }

    // ---- a troca ----
    // tipo: "nova" (pasta nova montada) ou "retirada" (volta para a anterior guardada)
    public static int Trocar(Estado st, string tipo, int serie, string versao, bool comTecnico)
    {
        if (EmAtendimento()) { Reg.Diz("atendimento em andamento: fica para a proxima vez"); return Fim.Adiado; }
        if (!comTecnico && JanelaAberta()) { Reg.Diz("janela do MM Remoto aberta: fica para a proxima vez"); return Fim.Adiado; }
        bool ligado = ServicoLigado();
        string id = ligado ? Id() : "";
        bool visivel = false;
        if (ligado)
        {
            if (id.Length == 0) { Reg.Diz("nao li o ID atual: nao troca"); return Fim.Adiado; }
            visivel = Visto(id, 40) == true;
            if (!visivel && !comTecnico) { Reg.Diz("este PC nao aparece no servidor de conexao agora: nao troca"); return Fim.Adiado; }
        }
        if (tipo == "nova")
        {
            ApagarPasta(Anterior);
            if (Directory.Exists(Anterior)) { Reg.Diz("pasta anterior presa: nao troca"); return Fim.Falhou; }
        }
        if (EmAtendimento()) { Reg.Diz("atendimento comecou agora: fica para a proxima vez"); return Fim.Adiado; }
        st["tipo"] = tipo;
        st["ligado"] = ligado ? "1" : "0";
        st["id"] = id;
        st["visivel"] = visivel ? "1" : "0";
        st["serie_de"] = Serie(Atual).ToString(CultureInfo.InvariantCulture);
        st["serie_para"] = serie.ToString(CultureInfo.InvariantCulture);
        st["versao"] = versao;
        st["icones"] = string.Join(",", SessoesComIcone());
        Tentativa(st, "mmremoto", serie);
        if (tipo == "retirada")
        {
            ApagarPasta(Nova);
            st.Passo("separando");
            Mover(Anterior, Nova);
        }
        Tarefa.CriarSocorro(Cfg.Exe, "--socorro"); // se este processo morrer, outro termina em ate 5 minutos
        st.Passo("parando");
        Teste.Aqui("parando");
        using (Process eu = Process.GetCurrentProcess()) eu.PriorityClass = ProcessPriorityClass.Normal; // pouco tempo fora do ar
        Stopwatch fora = Stopwatch.StartNew();
        Parar();
        GuardarConfig();
        st.Passo("trocando");
        Teste.Aqui("antes");
        if (!Mover(Atual, Anterior))
        {
            Reg.Diz("pasta do MM Remoto presa por outro programa: nada foi trocado");
            Encerrar(st, true);
            return Fim.Falhou;
        }
        Teste.Aqui("meio");
        if (!Mover(Nova, Atual))
        {
            Reg.Diz("pasta nova presa por outro programa: volta a anterior");
            return Voltar(st);
        }
        st.Passo("trocado");
        Teste.Aqui("trocado");
        return Concluir(st, fora);
    }

    static int Concluir(Estado st, Stopwatch fora)
    {
        bool ligado = st["ligado"] == "1";
        AtualizarRegistro();
        if (ligado && !Subir()) { Reg.Diz("o servico novo nao subiu"); return Voltar(st); }
        if (fora != null) Reg.Diz("trocado; servico parado por " + (fora.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s");
        st.Passo("confirmando");
        Teste.Aqui("confirmando");
        string motivo = Confirmar(st);
        if (motivo == null)
        {
            Reg.Diz("confirmado: serie " + st["serie_de"] + " para " + st["serie_para"]);
            bool retirada = st["tipo"] == "retirada";
            st["anterior_ate"] = retirada ? "" : DateTime.UtcNow.AddDays(7).ToString("s", CultureInfo.InvariantCulture);
            if (retirada) ApagarPasta(Anterior); // a serie recusada nao fica guardada
            st["tent.mmremoto"] = "";
            Encerrar(st, false);
            return Fim.Ok;
        }
        if (motivo == "?")
        {
            Reg.Diz("trocado, mas sem internet para confirmar: confere de novo em 5 minutos");
            return Fim.SemRede; // passo continua "confirmando" e a tarefa de socorro fica
        }
        Reg.Diz("a versao nova falhou: " + motivo);
        return Voltar(st);
    }

    // null = tudo certo; "?" = nao deu para perguntar ao servidor; outro = motivo da falha
    static string Confirmar(Estado st)
    {
        string v = Rodar(Exe, "--version", 20000);
        if (v != st["versao"]) return "versao diferente da esperada";
        if (st["ligado"] != "1") return null; // servico parado de proposito continua parado
        int pid, agora;
        if (Win.EstadoServico(Servico, out pid) != 4) return "servico nao ficou ligado";
        Stopwatch t = Stopwatch.StartNew();
        bool? visto = null;
        while (t.Elapsed.TotalSeconds < 60)
        {
            Thread.Sleep(2000);
            if (Win.EstadoServico(Servico, out agora) != 4 || agora != pid) return "servico caiu depois de " + (int)t.Elapsed.TotalSeconds + " s";
            // O servidor considera ligado quem falou com ele nos ultimos 30 s: antes disso a resposta ainda e da versao anterior.
            // Quem nao aparece ate 50 s volta logo, para o PC nao passar de 60 s sem acesso.
            if (st["visivel"] != "1" || visto == true || t.Elapsed.TotalSeconds < 35) continue;
            visto = Rede.Visivel(st["id"]);
            if (visto == false && t.Elapsed.TotalSeconds > 50) return "liga, mas nao aparece no servidor de conexao";
        }
        if (Id() != st["id"]) return "o ID mudou ou nao respondeu";
        if (st["visivel"] != "1") return null;
        if (visto != true) visto = Visto(st["id"], 20); // sem resposta do servidor ate aqui: da mais um tempo
        if (Win.EstadoServico(Servico, out agora) != 4 || agora != pid) return "servico caiu";
        return visto == true ? null : visto == false ? "liga, mas nao aparece no servidor de conexao" : "?";
    }

    static bool? Visto(string id, int segundos)
    {
        Stopwatch t = Stopwatch.StartNew();
        while (true)
        {
            bool? v = Rede.Visivel(id);
            if (v == true || t.Elapsed.TotalSeconds > segundos) return v;
            Thread.Sleep(5000);
        }
    }

    static int Voltar(Estado st)
    {
        st.Passo("voltando");
        Teste.Aqui("voltando");
        Parar();
        if (Directory.Exists(Anterior))
        {
            ApagarPasta(Ruim);
            if (Directory.Exists(Atual) && !Mover(Atual, Ruim))
            {
                Reg.Diz("nao consegui tirar a versao nova do lugar: tenta de novo em 5 minutos");
                return Fim.Falhou; // passo "voltando" + socorro
            }
            Teste.Aqui("voltando-meio");
            if (!Mover(Anterior, Atual)) { Reg.Diz("pasta anterior presa: tenta de novo em 5 minutos"); return Fim.Falhou; }
        }
        VoltarConfig();
        AtualizarRegistro();
        bool subiu = st["ligado"] != "1" || Subir();
        // Uma retirada que falhou deixa a pasta boa guardada de novo
        if (st["tipo"] == "retirada" && Directory.Exists(Ruim)) Mover(Ruim, Anterior);
        Reg.Diz(subiu ? "voltou para a serie " + Serie(Atual) : "voltou para a serie anterior, mas o servico nao subiu");
        Encerrar(st, false);
        return Fim.Voltou;
    }

    static void Encerrar(Estado st, bool subir)
    {
        if (subir && st["ligado"] == "1" && !ServicoLigado()) Subir();
        if (st["ligado"] == "1")
            foreach (string s in st["icones"].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                Win.AbrirNaSessao(int.Parse(s, CultureInfo.InvariantCulture), Exe, "--tray");
        foreach (string k in new[] { "tipo", "ligado", "id", "visivel", "serie_de", "serie_para", "versao", "icones" }) st[k] = "";
        st.Passo("");
        Tarefa.Apagar(Tarefa.Socorro);
        ApagarPasta(Cfg.Privado);
        ApagarPasta(Nova);
        ApagarPasta(Ruim);
    }

    // Termina o que ficou pela metade. Devolve true se havia algo.
    public static bool Recuperar(Estado st, out int fim)
    {
        fim = Fim.Ok;
        string p = st["passo"];
        bool atual = File.Exists(Exe), anterior = File.Exists(Path.Combine(Anterior, "MMRemoto.exe"));
        if (p == "")
        {
            // Sem anotacao, mas falta a pasta e existe a anterior: poe de volta (nao vale para desinstalado)
            if (atual) ApagarPasta(Nova); // sobra de uma montagem interrompida
            if (atual || !anterior || !NoRegistro) return false;
            Reg.Diz("pasta do MM Remoto sumiu: voltando a anterior");
            if (Mover(Anterior, Atual)) Subir();
            return true;
        }
        Reg.Diz("havia uma troca pela metade (passo " + p + ")");
        if (p == "separando")
        {
            if (!Directory.Exists(Anterior) && Directory.Exists(Nova)) Mover(Nova, Anterior);
            Encerrar(st, true);
        }
        else if (p == "parando" || (p == "trocando" && atual && !anterior && !Directory.Exists(Anterior)))
        {
            if (st["tipo"] == "retirada" && Directory.Exists(Nova)) Mover(Nova, Anterior);
            Encerrar(st, true); // o MM Remoto antigo esta inteiro
        }
        else if (p == "trocando" && !atual)
        {
            if (st["tipo"] == "retirada" && Directory.Exists(Nova))
            {
                // Anterior = a que estava em uso; Nova = a guardada. Desfaz sem perder nenhuma.
                Mover(Anterior, Atual);
                Mover(Nova, Anterior);
            }
            else Mover(Anterior, Atual);
            if (!Instalado) { Reg.Diz("pasta presa: tenta de novo em 5 minutos"); fim = Fim.Falhou; return true; }
            Encerrar(st, true);
            Reg.Diz("anterior posta de volta");
        }
        else if (p == "voltando") fim = Voltar(st);
        else fim = Concluir(st, null);
        return true;
    }

    public static void Tentativa(Estado st, string produto, int serie)
    {
        string[] t = st["tent." + produto].Split(':');
        int n = t.Length == 2 && t[0] == serie.ToString(CultureInfo.InvariantCulture) ? int.Parse(t[1], CultureInfo.InvariantCulture) : 0;
        st["tent." + produto] = serie + ":" + (n + 1);
        st.Gravar();
    }

    public static bool Esgotou(Estado st, string produto, int serie)
    {
        return st["tent." + produto] == serie + ":2";
    }

    // ---- configuracao: copia so durante a troca, em pasta de administrador ----
    static string PastaConfig
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                @"ServiceProfiles\LocalService\AppData\Roaming\MMRemoto\config");
        }
    }

    static void GuardarConfig()
    {
        try
        {
            ApagarPasta(Cfg.Privado);
            Win.PastaSoAdmin(Cfg.Privado);
            if (!Directory.Exists(PastaConfig)) return;
            foreach (string f in Directory.GetFiles(PastaConfig, "*.toml"))
                File.Copy(f, Path.Combine(Cfg.Privado, Path.GetFileName(f)), true);
            File.WriteAllText(Path.Combine(Cfg.Privado, "completa"), "");
        }
        catch (IOException) { Reg.Diz("nao guardei a copia da configuracao"); }
        catch (UnauthorizedAccessException) { Reg.Diz("nao guardei a copia da configuracao"); }
    }

    static void VoltarConfig()
    {
        if (!File.Exists(Path.Combine(Cfg.Privado, "completa"))) return;
        foreach (string f in Directory.GetFiles(Cfg.Privado, "*.toml"))
            try { File.Copy(f, Path.Combine(PastaConfig, Path.GetFileName(f)), true); }
            catch (IOException) { Reg.Diz("um arquivo de configuracao ficou como estava"); }
    }

    // Versao mostrada em "Aplicativos instalados"
    static void AtualizarRegistro()
    {
        try
        {
            string v = Rodar(Exe, "--version", 20000), data = Rodar(Exe, "--build-date", 20000);
            if (v.Length == 0) return;
            using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey k = b.OpenSubKey(ChaveRegistro, true))
            {
                if (k == null) return;
                k.SetValue("DisplayVersion", v);
                k.SetValue("Version", v);
                if (data.Length > 0) k.SetValue("BuildDate", data);
                string[] p = v.Split('.');
                string[] nomes = { "VersionMajor", "VersionMinor", "VersionBuild" };
                for (int i = 0, n; i < 3 && i < p.Length; i++) if (int.TryParse(p[i], out n)) k.SetValue(nomes[i], n, RegistryValueKind.DWord);
            }
        }
        catch (UnauthorizedAccessException) { }
    }

    static bool Mover(string de, string para)
    {
        for (int i = 0; i < 20; i++) // ate 10 s: o antivirus costuma soltar logo
        {
            if (Win.Mover(de, para, false)) return true;
            Thread.Sleep(500);
        }
        return false;
    }

    public static void ApagarPasta(string p)
    {
        for (int i = 0; i < 5 && Directory.Exists(p); i++)
        {
            try { Directory.Delete(p, true); }
            catch (IOException) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException)
            {
                try { foreach (string f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); } catch { }
                Thread.Sleep(500);
            }
        }
    }
}

static class Tarefa
{
    public const string Nome = "Atualizador MM", Socorro = "Atualizador MM - terminar troca";

    public static void Criar()
    {
        Random r = new Random(BitConverter.ToInt32(Win.Sorteio(4), 0));
        DateTime inicio = DateTime.Today.AddMinutes(r.Next(0, 360)); // cada PC no seu minuto
        string gatilhos =
            "<CalendarTrigger><Repetition><Interval>PT6H</Interval></Repetition><StartBoundary>" + inicio.ToString("s", CultureInfo.InvariantCulture)
            + "</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>"
            + "<BootTrigger/>"                                                   // sem atraso: so termina troca pela metade
            + "<BootTrigger><Delay>PT" + r.Next(5, 31) + "M</Delay></BootTrigger>"; // conferencia ao ligar
        Registrar(Nome, gatilhos, Cfg.Exe, "--rodar", "Mantem o MM Remoto atualizado. MM Assistencia Tecnica.");
    }

    public static void CriarSocorro(string exe, string args)
    {
        string g = "<TimeTrigger><Repetition><Interval>PT5M</Interval></Repetition><StartBoundary>"
            + DateTime.Now.AddMinutes(5).ToString("s", CultureInfo.InvariantCulture) + "</StartBoundary></TimeTrigger><BootTrigger/>";
        Registrar(Socorro, g, exe, args, "Termina uma atualizacao interrompida. Sai sozinha.");
    }

    static void Registrar(string nome, string gatilhos, string exe, string args, string descricao)
    {
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
            + "<RegistrationInfo><Author>MM Assistencia Tecnica</Author><Description>" + descricao + "</Description></RegistrationInfo>"
            + "<Triggers>" + gatilhos + "</Triggers>"
            + "<Principals><Principal id=\"a\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
            + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
            + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable>"
            + "<ExecutionTimeLimit>PT1H</ExecutionTimeLimit><Priority>7</Priority></Settings>"
            + "<Actions Context=\"a\"><Exec><Command>\"" + exe + "\"</Command><Arguments>" + args + "</Arguments></Exec></Actions></Task>";
        string arq = Path.Combine(Cfg.Dados, "tarefa.xml");
        File.WriteAllText(arq, xml, Encoding.Unicode);
        try { if (Schtasks("/create /f /tn \"" + nome + "\" /xml \"" + arq + "\"") != 0) throw new Exception("nao criei a tarefa agendada"); }
        finally { Win.Apagar(arq); }
    }

    public static void Apagar(string nome) { if (Schtasks("/query /tn \"" + nome + "\"") == 0) Schtasks("/delete /f /tn \"" + nome + "\""); }

    static int Schtasks(string args)
    {
        ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
        i.UseShellExecute = false;
        i.CreateNoWindow = true;
        using (Process p = Process.Start(i)) { p.WaitForExit(30000); return p.HasExited ? p.ExitCode : -1; }
    }
}

// Atualizacao do proprio atualizador: produto separado, nunca na mesma execucao de uma troca do MM Remoto.
static class Proprio
{
    public static int Atualizar(Estado st, Manifesto m, Stopwatch relogio)
    {
        string novo = Programa.Baixar(st, m, relogio), exeNovo = Path.Combine(Cfg.Dados, "AtualizadorMM.novo.exe");
        File.Copy(novo, exeNovo, true);
        if (MMRemoto.Rodar(exeNovo, "--serie", 20000) != m.Serie.ToString(CultureInfo.InvariantCulture))
        {
            Win.Apagar(exeNovo);
            MMRemoto.Tentativa(st, "atualizador", m.Serie);
            throw new Recusa("o atualizador novo nao abre ou e de outra serie");
        }
        MMRemoto.Tentativa(st, "atualizador", m.Serie);
        Win.Apagar(Cfg.ExeVelho);
        File.Copy(Cfg.Exe, Cfg.ExeAnterior, true);
        st["passo_proprio"] = "trocando";
        st.Gravar();
        Tarefa.CriarSocorro(Cfg.ExeAnterior, "--reparar"); // a copia conserta se faltar o principal
        if (!Win.Mover(Cfg.Exe, Cfg.ExeVelho, true)) { Terminar(st); throw new Recusa("atualizador preso por outro programa"); }
        Teste.Aqui("proprio-meio");
        if (!Win.Mover(exeNovo, Cfg.Exe, true)) File.Copy(Cfg.ExeAnterior, Cfg.Exe, true);
        Teste.Aqui("proprio-trocado");
        int fim = Validar(st, m.Serie);
        Win.Apagar(novo);
        return fim;
    }

    static int Validar(Estado st, int serie)
    {
        // O novo precisa conseguir baixar e conferir os arquivos de versao; senao ninguem mais o conserta
        bool ok = File.Exists(Cfg.Exe) && MMRemoto.Rodar(Cfg.Exe, "--teste-proprio", 90000) == "ok";
        if (!ok)
        {
            Win.Mover(Cfg.Exe, Cfg.ExeVelho + "." + DateTime.UtcNow.Ticks, true);
            File.Copy(Cfg.ExeAnterior, Cfg.Exe, true);
            Reg.Diz("atualizador novo falhou: voltou o anterior");
        }
        else { Reg.Diz("atualizador na serie " + Programa.SerieDe(Cfg.Exe)); if (serie > 0) st["tent.atualizador"] = ""; }
        Terminar(st);
        return ok ? Fim.Ok : Fim.Voltou;
    }

    static void Terminar(Estado st)
    {
        st["passo_proprio"] = "";
        st.Gravar();
        Tarefa.Apagar(Tarefa.Socorro);
    }

    // Chamado pela copia (AtualizadorMM.anterior.exe) quando a troca foi interrompida
    public static int Reparar(Estado st)
    {
        if (st["passo_proprio"] == "" && File.Exists(Cfg.Exe)) { Tarefa.Apagar(Tarefa.Socorro); return Fim.NadaAFazer; }
        Reg.Diz("troca do atualizador pela metade: conferindo");
        if (!File.Exists(Cfg.Exe)) File.Copy(Cfg.ExeAnterior, Cfg.Exe, true);
        return Validar(st, 0);
    }
}

static class Win
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string de, string para, int f);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int a, bool b, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int c, IntPtr b, int n, out int r);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManager(string m, string d, int a);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenService(IntPtr s, string n, int a);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool QueryServiceStatusEx(IntPtr s, int l, int[] b, int n, out int p);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(int s, out IntPtr t);
    [DllImport("userenv.dll", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr e, IntPtr t, bool h);
    [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(IntPtr e);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUser(IntPtr t, string app, StringBuilder cmd, IntPtr a, IntPtr b, bool h, int f, IntPtr env, string dir,
        ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string r1, desktop, title;
        public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public IntPtr r3, i, o, e;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr p, t; public int pid, tid; }

    public static bool Mover(string de, string para, bool porCima) { return MoveFileEx(de, para, 8 | (porCima ? 1 : 0)); } // 8 = grava antes de voltar
    public static void Apagar(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    public static long Livre(string p) { return new DriveInfo(Path.GetPathRoot(p)).AvailableFreeSpace; }
    public static bool DiscoCheio(IOException e) { int c = Marshal.GetHRForException(e) & 0xFFFF; return c == 112 || c == 39; }

    public static string Hex(byte[] b)
    {
        using (SHA256 s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
    }

    public static byte[] Sorteio(int n)
    {
        byte[] b = new byte[n];
        using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return b;
    }

    public static string CaminhoDe(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            StringBuilder s = new StringBuilder(1024);
            int n = s.Capacity;
            return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    public static string LinhaDeComando(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid), b = Marshal.AllocHGlobal(65536);
        try
        {
            int r;
            if (h == IntPtr.Zero || NtQueryInformationProcess(h, 60, b, 65536, out r) != 0) return "";
            return Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, IntPtr.Size), (ushort)Marshal.ReadInt16(b) / 2) ?? "";
        }
        finally { Marshal.FreeHGlobal(b); if (h != IntPtr.Zero) CloseHandle(h); }
    }

    // 4 = ligado, 1 = parado, 0 = nao existe
    public static int EstadoServico(string nome, out int pid)
    {
        pid = 0;
        IntPtr m = OpenSCManager(null, null, 1), s = IntPtr.Zero;
        try
        {
            s = m == IntPtr.Zero ? IntPtr.Zero : OpenService(m, nome, 4);
            int[] b = new int[9];
            int n;
            if (s == IntPtr.Zero || !QueryServiceStatusEx(s, 0, b, 36, out n)) return 0;
            pid = b[7];
            return b[1];
        }
        finally { if (s != IntPtr.Zero) CloseServiceHandle(s); if (m != IntPtr.Zero) CloseServiceHandle(m); }
    }

    // Reabre o icone perto do relogio na sessao de quem estava usando
    public static void AbrirNaSessao(int sessao, string exe, string args)
    {
        IntPtr t;
        if (!WTSQueryUserToken(sessao, out t))
        {
            // Chamado pelo instalador (administrador, nao SYSTEM): abre na propria sessao
            using (Process eu = Process.GetCurrentProcess())
                if (eu.SessionId == sessao) try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }).Dispose(); } catch { }
            return;
        }
        IntPtr env = IntPtr.Zero;
        try
        {
            CreateEnvironmentBlock(out env, t, false);
            STARTUPINFO si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.desktop = "winsta0\\default";
            PROCESS_INFORMATION pi;
            if (CreateProcessAsUser(t, exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0x400, env,
                Path.GetDirectoryName(exe), ref si, out pi)) { CloseHandle(pi.p); CloseHandle(pi.t); }
            else Reg.Diz("nao reabri o icone perto do relogio");
        }
        finally { if (env != IntPtr.Zero) DestroyEnvironmentBlock(env); CloseHandle(t); }
    }

    public static void PastaSoAdmin(string p)
    {
        DirectorySecurity s = new DirectorySecurity();
        s.SetAccessRuleProtection(true, false);
        foreach (WellKnownSidType q in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(q, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(p, s);
    }
}

// Ganchos so da versao de teste: interromper num passo e fingir que o PC acabou de ligar.
static class Teste
{
#if TESTE
    static string Valor(string k)
    {
        try
        {
            foreach (string l in File.ReadAllLines(Path.Combine(Cfg.Dados, "teste.txt")))
                if (l.StartsWith(k + "=", StringComparison.Ordinal)) return l.Substring(k.Length + 1);
        }
        catch (IOException) { }
        return "";
    }
    public static void Aqui(string passo)
    {
        if (Valor("parar_em") != passo) return;
        File.Delete(Path.Combine(Cfg.Dados, "teste.txt"));
        Reg.Diz("TESTE: interrompido em " + passo);
        Process.GetCurrentProcess().Kill();
        Thread.Sleep(Timeout.Infinite);
    }
    public static double MinutosLigado() { string v = Valor("ligado_ha"); return v == "" ? 999 : double.Parse(v, CultureInfo.InvariantCulture); }
#else
    public static void Aqui(string passo) { }
    public static double MinutosLigado() { return Win.GetTickCount64() / 60000.0; }
#endif
}

static class Programa
{
    static int Main(string[] a)
    {
        string cmd = a.Length > 0 ? a[0] : "";
        if (cmd == "--serie") { Console.WriteLine(Cfg.SerieAtualizador); return 0; }
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return Fim.SemPermissao;
        if (cmd == "--teste-proprio") return TesteProprio();
        if (cmd == "--instalar") Directory.CreateDirectory(Cfg.Dados);
        if (!Directory.Exists(Cfg.Dados)) return Fim.SemPermissao;

        // Uma execucao por vez. A trava fica em pasta que usuario comum nao grava.
        FileStream trava;
        try { trava = new FileStream(Path.Combine(Cfg.Dados, "trava"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return Fim.Ocupado; }
        using (trava)
        {
            try
            {
                using (Process eu = Process.GetCurrentProcess()) eu.PriorityClass = ProcessPriorityClass.BelowNormal;
                Estado st = Estado.Ler();
                switch (cmd)
                {
                    case "--instalar": return Instalar(st, a.Length > 1 ? a[1] : "todos");
                    case "--desinstalar": Remover(); return Fim.Ok;
                    case "--rodar": return Rodar(st, false);
                    case "--agora": return Rodar(st, true);
                    case "--socorro": return Socorrer(st);
                    case "--reparar": return Proprio.Reparar(st);
                    case "--trocar-com": return TrocarCom(st, a[1]);
                    default: return Fim.NadaAFazer;
                }
            }
            catch (SemRede e) { Reg.Diz(e.Message); return Fim.SemRede; }
            catch (Recusa e) { Reg.Diz("recusado: " + e.Message); return Fim.Recusado; }
            catch (Exception e) { Reg.Diz("erro inesperado: " + e.GetType().Name + " em " + Onde(e)); return Fim.Falhou; }
        }
    }

    // Nome do metodo, sem a mensagem: ela poderia trazer dado do PC
    static string Onde(Exception e) { MethodBase m = new StackTrace(e).GetFrame(0) == null ? null : new StackTrace(e).GetFrame(0).GetMethod(); return m == null ? "?" : m.Name; }

    static int Instalar(Estado st, string canal)
    {
        string eu = Assembly.GetExecutingAssembly().Location;
        if (!eu.Equals(Cfg.Exe, StringComparison.OrdinalIgnoreCase) && !(File.Exists(Cfg.Exe) && SerieDe(Cfg.Exe) >= Cfg.SerieAtualizador))
        {
            Win.Apagar(Cfg.ExeVelho);
            if (File.Exists(Cfg.Exe)) Win.Mover(Cfg.Exe, Cfg.ExeVelho, true);
            File.Copy(eu, Cfg.Exe, true);
        }
        // PC que ja era de teste ou piloto continua sendo, se o instalador nao disser outra coisa
        if (canal == "teste" || canal == "piloto" || st["canal"] == "") st["canal"] = canal == "teste" || canal == "piloto" ? canal : "todos";
        if (st["sorteio"] == "") st["sorteio"] = (BitConverter.ToUInt32(Win.Sorteio(4), 0) % 100).ToString(CultureInfo.InvariantCulture);
        st.Gravar();
        Tarefa.Criar();
        Reg.Diz("atualizador instalado, serie " + Cfg.SerieAtualizador);
        return Fim.Ok;
    }

    public static int SerieDe(string exe) { int n; return int.TryParse(MMRemoto.Rodar(exe, "--serie", 20000), out n) ? n : 0; }

    static int Socorrer(Estado st)
    {
        int fim;
        if (MMRemoto.Recuperar(st, out fim)) return fim;
        Tarefa.Apagar(Tarefa.Socorro);
        return Fim.NadaAFazer;
    }

    static int Rodar(Estado st, bool agora)
    {
        Stopwatch relogio = Stopwatch.StartNew();
        int fim;
        if (MMRemoto.Recuperar(st, out fim)) return fim;
        if (st["passo_proprio"] != "") return Proprio.Reparar(st);
        if (!agora && Teste.MinutosLigado() < 4) return Fim.NadaAFazer; // acabou de ligar: a conferencia vem depois
        if (!MMRemoto.Instalado && !MMRemoto.NoRegistro)
        {
            Reg.Diz("MM Remoto desinstalado: o atualizador sai tambem");
            Remover();
            return Fim.Ok;
        }
        DateTime ult, ate;
        DateTimeStyles u = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        if (DateTime.TryParse(st["anterior_ate"], CultureInfo.InvariantCulture, u, out ate) && DateTime.UtcNow > ate)
        {
            MMRemoto.ApagarPasta(MMRemoto.Anterior);
            st["anterior_ate"] = "";
            Reg.Diz("pasta anterior apagada (7 dias)");
        }
        string local = Path.Combine(Cfg.Dados, "local.txt");
        if (File.Exists(local)) return AplicarLocal(st, local);
        if (!agora && DateTime.TryParse(st["conferido"], CultureInfo.InvariantCulture, u, out ult)
            && Math.Abs((DateTime.UtcNow - ult).TotalHours) < 5.5) return Fim.NadaAFazer;
        st["conferido"] = DateTime.UtcNow.ToString("s", CultureInfo.InvariantCulture); // sem internet tambem conta: nao insiste
        st.Gravar();

        int r = Conferir(st, relogio);
        return r == Fim.NadaAFazer ? ConferirProprio(st, relogio) : r;
    }

    static int Conferir(Estado st, Stopwatch relogio)
    {
        if (!MMRemoto.Instalado) return Fim.NadaAFazer;
        byte[] b = Rede.ArquivoDeVersao("mm-remoto.txt");
        if (b == null) return Fim.NadaAFazer;
        Manifesto m = Manifesto.Abrir(b, "mm-remoto");
        m.ConferirPrazoEOrdem(st);
        int tenho = MMRemoto.Serie(MMRemoto.Atual);
        if (m.Recusar.Contains(tenho))
        {
            int guardada = MMRemoto.Serie(MMRemoto.Anterior);
            string exe = Path.Combine(MMRemoto.Anterior, "MMRemoto.exe");
            if (File.Exists(exe) && !m.Recusar.Contains(guardada) && !MMRemoto.Esgotou(st, "mmremoto", guardada))
            {
                Reg.Diz("serie " + tenho + " retirada: volta para a " + guardada);
                return MMRemoto.Trocar(st, "retirada", guardada, MMRemoto.Rodar(exe, "--version", 20000), false);
            }
        }
        if (m.Segurar || m.Serie <= tenho || m.Recusar.Contains(m.Serie) || !m.ServePara(st)) return Fim.NadaAFazer;
        if (MMRemoto.Esgotou(st, "mmremoto", m.Serie)) return Fim.NadaAFazer;
        // Pacote + pasta nova; a atual vira a anterior sem ocupar mais
        if (Win.Livre(Cfg.ProgramFiles) < m.Tamanho * 4 + 100L * 1024 * 1024) throw new Recusa("disco cheio: nem comeca");
        string zip = Baixar(st, m, relogio);
        return Aplicar(st, zip, m, false);
    }

    // Pacote que nao confere conta como tentativa, para nao baixar 33 MB a cada 6 horas para sempre
    public static string Baixar(Estado st, Manifesto m, Stopwatch relogio)
    {
        try { return Rede.Pacote(m, relogio); }
        catch (Recusa e)
        {
            if (!e.Message.StartsWith("disco cheio", StringComparison.Ordinal)) MMRemoto.Tentativa(st, m.Produto == "atualizador" ? "atualizador" : "mmremoto", m.Serie);
            throw;
        }
    }

    static int Aplicar(Estado st, string zip, Manifesto m, bool comTecnico)
    {
        try { MMRemoto.Preparar(zip, m); }
        catch (Recusa e)
        {
            // Pacote que nao serve conta como tentativa; disco cheio nao, porque passa
            if (!e.Message.StartsWith("disco cheio", StringComparison.Ordinal)) MMRemoto.Tentativa(st, "mmremoto", m.Serie);
            MMRemoto.ApagarPasta(MMRemoto.Nova);
            throw;
        }
        int r = MMRemoto.Trocar(st, "nova", m.Serie, m.Versao, comTecnico);
        if (r == Fim.Adiado) MMRemoto.ApagarPasta(MMRemoto.Nova); // o pacote baixado fica; so a pasta e remontada
        if (r == Fim.Ok) Win.Apagar(zip);
        return r;
    }

    // Instalador: pacote e arquivo de versao assinado vem na pasta dele. Mesma assinatura, soma e troca.
    // Prazo e etapa nao valem aqui, porque ha uma pessoa com permissao de administrador instalando.
    static int TrocarCom(Estado st, string pasta)
    {
        int fim;
        if (MMRemoto.Recuperar(st, out fim) && fim != Fim.Ok && fim != Fim.Voltou) return fim;
        byte[] b = File.ReadAllBytes(Path.Combine(pasta, "mm-remoto.txt"));
        Manifesto m = Manifesto.Abrir(b, "mm-remoto");
        if (m.Serie <= MMRemoto.Serie(MMRemoto.Atual)) return Fim.NadaAFazer;
        string pronto = Path.Combine(Cfg.Dados, "pacote-" + m.Sha256.Substring(0, 16) + ".zip");
        File.Copy(Path.Combine(pasta, m.Arquivo), pronto, true); // copia primeiro, confere depois
        if (!Rede.Confere(pronto, m)) { Win.Apagar(pronto); throw new Recusa("pacote do instalador nao confere"); }
        string local = Path.Combine(Cfg.Dados, "local.txt");
        File.WriteAllBytes(local, b);
        return AplicarLocal(st, local);
    }

    static int AplicarLocal(Estado st, string local)
    {
        int r = Fim.Falhou;
        try
        {
            Manifesto m = Manifesto.Abrir(File.ReadAllBytes(local), "mm-remoto");
            string zip = Path.Combine(Cfg.Dados, "pacote-" + m.Sha256.Substring(0, 16) + ".zip");
            if (m.Serie <= MMRemoto.Serie(MMRemoto.Atual) || MMRemoto.Esgotou(st, "mmremoto", m.Serie)) return r = Fim.NadaAFazer;
            if (!File.Exists(zip) || !Rede.Confere(zip, m)) throw new Recusa("pacote do instalador nao esta mais aqui");
            return r = Aplicar(st, zip, m, true);
        }
        finally { if (r != Fim.Adiado) Win.Apagar(local); } // em atendimento: termina na proxima vez
    }

    static int ConferirProprio(Estado st, Stopwatch relogio)
    {
        Win.Apagar(Cfg.ExeVelho);
        foreach (string f in Directory.GetFiles(Cfg.Pasta, "AtualizadorMM.velho.exe.*")) Win.Apagar(f);
        byte[] b = Rede.ArquivoDeVersao("atualizador.txt");
        if (b == null) return Fim.NadaAFazer;
        Manifesto m = Manifesto.Abrir(b, "atualizador");
        m.ConferirPrazoEOrdem(st);
        if (m.Segurar || m.Serie <= Cfg.SerieAtualizador || m.Recusar.Contains(m.Serie) || !m.ServePara(st)
            || MMRemoto.Esgotou(st, "atualizador", m.Serie)) return Fim.NadaAFazer;
        return Proprio.Atualizar(st, m, relogio);
    }

    // Prova que esta versao abre, alcanca o servidor e confere a assinatura
    static int TesteProprio()
    {
        try
        {
            byte[] b = Rede.ArquivoDeVersao("atualizador.txt");
            if (b == null) return Fim.Falhou;
            Manifesto.Abrir(b, "atualizador");
            Estado.Ler();
            Console.WriteLine("ok");
            return 0;
        }
        catch (Exception) { return Fim.Falhou; }
    }

    static void Remover()
    {
        Tarefa.Apagar(Tarefa.Socorro);
        Tarefa.Apagar(Tarefa.Nome);
        MMRemoto.ApagarPasta(MMRemoto.Nova);
        MMRemoto.ApagarPasta(MMRemoto.Anterior);
        MMRemoto.ApagarPasta(Cfg.Privado);
        // O programa nao apaga a si mesmo aberto: o Windows termina depois que ele sai
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        ProcessStartInfo i = new ProcessStartInfo(cmd, "/d /c ping -n 4 127.0.0.1 >nul & rd /s /q \"" + Cfg.Pasta + "\"");
        i.UseShellExecute = false;
        i.CreateNoWindow = true;
        i.WorkingDirectory = Environment.SystemDirectory;
        Process.Start(i).Dispose();
    }
}
