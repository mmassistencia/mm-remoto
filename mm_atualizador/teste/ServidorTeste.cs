// So para TESTE: servidor HTTPS local com falhas de proposito. Uso: ServidorTeste <pasta> <prefixo>...
// controle.txt na pasta: cortar=50 (derruba uma vez aos 50%). acessos.txt: uma linha por pedido, com bytes enviados.
using System; using System.IO; using System.Net; using System.Threading;
static class ServidorTeste
{
    static readonly object trava = new object();
    static string pasta;
    static void Main(string[] a)
    {
        if (a[0] == "contar") { Contar(int.Parse(a[1]), int.Parse(a[2]), a[3]); return; }
        pasta = a[0];
        HttpListener h = new HttpListener();
        for (int i = 1; i < a.Length; i++) h.Prefixes.Add(a[i]);
        h.Start();
        while (true) { HttpListenerContext c = h.GetContext(); ThreadPool.QueueUserWorkItem(delegate { try { Atende(c); } catch { try { c.Response.Abort(); } catch { } } }); }
    }
    // Fica no meio e soma os bytes que passam (rede real de uma conferencia, com o HTTPS)
    static void Contar(int de, int para, string arq)
    {
        System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(IPAddress.Any, de);
        l.Start();
        while (true)
        {
            System.Net.Sockets.TcpClient c = l.AcceptTcpClient(), d = new System.Net.Sockets.TcpClient("127.0.0.1", para);
            Copia(c, d, arq, "envio"); Copia(d, c, arq, "recepcao");
        }
    }
    static void Copia(System.Net.Sockets.TcpClient x, System.Net.Sockets.TcpClient y, string arq, string t)
    {
        new Thread(delegate()
        {
            long n = 0; byte[] b = new byte[65536];
            try { for (int k; (k = x.GetStream().Read(b, 0, b.Length)) > 0; ) { n += k; y.GetStream().Write(b, 0, k); } } catch { x.Close(); y.Close(); } // um lado morreu: solta o outro
            try { y.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send); } catch { }
            lock (trava) File.AppendAllText(arq, t + " " + n + "\r\n");
        }) { IsBackground = true }.Start();
    }
    static void Anota(string t) { lock (trava) File.AppendAllText(Path.Combine(pasta, "acessos.txt"), t + "\r\n"); }
    static void Atende(HttpListenerContext c)
    {
        string nome = c.Request.Url.AbsolutePath.TrimStart('/');
        if (nome.StartsWith("api/", StringComparison.Ordinal))
        {
            string corpo = new StreamReader(c.Request.InputStream).ReadToEnd();
            if (nome == "api/mm/registrar" && File.Exists(Path.Combine(pasta, "sem-cadastro.txt"))) { c.Response.StatusCode = 500; c.Response.Close(); return; }
            if (nome == "api/mm/registrar") File.AppendAllText(Path.Combine(pasta, "cadastros.txt"), corpo + "\r\n");
            byte[] ok = System.Text.Encoding.ASCII.GetBytes("{}");
            c.Response.ContentType = "application/json"; c.Response.OutputStream.Write(ok, 0, ok.Length); c.Response.Close(); return;
        }
        string arq = Path.Combine(pasta, Path.GetFileName(nome));
        if (nome.Length == 0 || nome == "controle.txt" || !File.Exists(arq)) { Anota(nome + " 404"); c.Response.StatusCode = 404; c.Response.Close(); return; }
        using (FileStream f = new FileStream(arq, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            long de = 0, total = f.Length, corte = -1;
            string r = c.Request.Headers["Range"];
            if (r != null) { de = long.Parse(r.Substring(6).Split('-')[0]); c.Response.StatusCode = 206; c.Response.Headers["Content-Range"] = "bytes " + de + "-" + (total - 1) + "/" + total; }
            string ctl = Path.Combine(pasta, "controle.txt");
            if (nome.EndsWith(".zip", StringComparison.Ordinal) && File.Exists(ctl))
            {
                string t = File.ReadAllText(ctl).Trim();
                if (t.StartsWith("cortar=", StringComparison.Ordinal)) { corte = total * int.Parse(t.Substring(7)) / 100; File.Delete(ctl); }
            }
            c.Response.ContentLength64 = total - de;
            f.Position = de;
            byte[] b = new byte[16384]; long env = 0;
            try
            {
                for (int n; (n = f.Read(b, 0, b.Length)) > 0; )
                {
                    if (corte >= 0 && de + env + n > corte) { n = (int)Math.Max(0, corte - de - env); if (n > 0) { c.Response.OutputStream.Write(b, 0, n); env += n; } c.Response.OutputStream.Flush(); Thread.Sleep(1500); Anota(nome + " de=" + de + " enviado=" + env + " CORTADO"); c.Response.Abort(); return; }
                    c.Response.OutputStream.Write(b, 0, n); env += n;
                }
                c.Response.Close(); Anota(nome + " de=" + de + " enviado=" + env);
            }
            catch { Anota(nome + " de=" + de + " enviado=" + env + " INTERROMPIDO"); throw; }
        }
    }
}
