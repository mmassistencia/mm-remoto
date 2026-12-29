// Testes sem administrador e sem tocar no sistema: tudo numa pasta temporaria, servidor em http://localhost.
// Compilar junto com AtualizadorMM.cs usando /main:Local
using System; using System.Collections.Generic; using System.Diagnostics; using System.Globalization; using System.IO; using System.IO.Compression;
using System.Reflection; using System.Security.Cryptography; using System.Text;
static class Local
{
    static int falhas; static string t; static byte[] k1, k2, k3;
    static void Confere(string n, bool ok) { Console.WriteLine((ok ? "OK     " : "FALHOU ") + n); if (!ok) falhas++; }
    static void Troca(Type c, string campo, object v) { c.GetField(campo, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, v); }
    static string Recusou(Action a) { try { a(); return null; } catch (Recusa e) { return e.Message; } }
    static byte[] Assina(byte[] k, string corpo)
    {
        byte[] b = Encoding.UTF8.GetBytes(corpo);
        using (CngKey c = CngKey.Import(k, CngKeyBlobFormat.EccPrivateBlob)) using (ECDsaCng e = new ECDsaCng(c))
        { e.HashAlgorithm = CngAlgorithm.Sha256; return Encoding.UTF8.GetBytes("MM1 " + Convert.ToBase64String(e.SignData(b)) + "\n" + corpo); }
    }
    static string Corpo(string arq, long tam, string sha, int numero, int serie, string extra)
    {
        string s = "produto=mm-remoto\nnumero=" + numero + "\nserie=" + serie + "\nversao=1.5.5\narquivo=" + arq + "\ntamanho=" + tam + "\nsha256=" + sha
            + "\netapa=todos\nparte=100\nsegurar=0\nrecusar=\nemitido=2026-12-28T00:00:00Z\nvale_ate=2030-01-01T00:00:00Z\n";
        foreach (string x in extra.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
        { string k = x.Substring(0, x.IndexOf('=')); s = System.Text.RegularExpressions.Regex.Replace(s, "(?m)^" + k + "=.*$", x); }
        return s;
    }
    static int Main(string[] a)
    {
        t = Path.GetFullPath(a[0]); string web = Path.Combine(t, "web"), dados = Path.Combine(t, "dados");
        k1 = File.ReadAllBytes(a[1]); k2 = File.ReadAllBytes(a[2]); k3 = File.ReadAllBytes(a[3]);
        Troca(typeof(Cfg), "ProgramFiles", t); Troca(typeof(Cfg), "Dados", dados); Troca(typeof(Cfg), "Endereco", a[4]);
        Directory.CreateDirectory(web); Directory.CreateDirectory(dados);
        return Testes(a, web, dados); // outro metodo: as pastas do MMRemoto so sao calculadas depois da troca acima
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Testes(string[] a, string web, string dados)
    {
        if (!MMRemoto.Nova.StartsWith(t) || !Cfg.Dados.StartsWith(t)) { Console.WriteLine("pastas nao isoladas"); return 2; }

        string sha0 = new string('0', 64), c0 = Corpo("p.zip", 10, sha0, 5, 11, "");
        Manifesto m = Manifesto.Abrir(Assina(k1, c0), "mm-remoto"); Confere("assinatura boa", m.Serie == 11);
        Confere("chave reserva", Manifesto.Abrir(Assina(k2, c0), "mm-remoto").Serie == 11);
        Confere("outra chave", Recusou(delegate { Manifesto.Abrir(Assina(k3, c0), "mm-remoto"); }) != null);
        byte[] alt = Assina(k1, c0); alt[alt.Length - 3] ^= 1; Confere("alterado", Recusou(delegate { Manifesto.Abrir(alt, "mm-remoto"); }) != null);
        Confere("outro produto", Recusou(delegate { Manifesto.Abrir(Assina(k1, c0), "atualizador"); }) != null);
        foreach (string n in new[] { "../p.zip", "..\\p.zip", "https://x/p.zip", "C:p.zip", "a..b", "", "p.zip ", "p?.zip" })
            Confere("nome recusado: '" + n + "'", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo(n, 10, sha0, 5, 11, "")), "mm-remoto"); }) != null);
        Confere("linha repetida", Recusou(delegate { Manifesto.Abrir(Assina(k1, c0 + "serie=99\n"), "mm-remoto"); }) != null);
        Confere("linha faltando", Recusou(delegate { Manifesto.Abrir(Assina(k1, c0.Replace("etapa=todos\n", "")), "mm-remoto"); }) != null);
        Confere("tamanho negativo", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo("p.zip", -1, sha0, 5, 11, "")), "mm-remoto"); }) != null);
        Estado st = Estado.Ler(); st["canal"] = "todos"; st["sorteio"] = "30";
        m.ConferirPrazoEOrdem(st); m.ConferirPrazoEOrdem(st); Confere("mesmo arquivo de novo e aceito", true);
        Confere("numero menor", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo("p.zip", 10, sha0, 4, 12, "")), "mm-remoto").ConferirPrazoEOrdem(st); }) != null);
        Confere("mesmo numero, outro conteudo", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo("p.zip", 10, sha0, 5, 12, "")), "mm-remoto").ConferirPrazoEOrdem(st); }) != null);
        Confere("vencido", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo("p.zip", 10, sha0, 6, 12, "vale_ate=2026-01-01T00:00:00Z")), "mm-remoto").ConferirPrazoEOrdem(st); }) != null);
        Confere("data no futuro", Recusou(delegate { Manifesto.Abrir(Assina(k1, Corpo("p.zip", 10, sha0, 6, 12, "emitido=2029-01-01T00:00:00Z")), "mm-remoto").ConferirPrazoEOrdem(st); }) != null);
        Confere("ultimo numero ficou gravado", Estado.Ler().Num("num.mm-remoto") == 5);
        Func<string, bool> serve = delegate(string x) { return Manifesto.Abrir(Assina(k1, Corpo("p.zip", 10, sha0, 6, 12, x)), "mm-remoto").ServePara(st); };
        Confere("etapas e porcentagem", !serve("etapa=teste") && !serve("etapa=piloto") && serve("parte=31") && !serve("parte=30"));
        st["canal"] = "teste"; Confere("PC de teste recebe antes", serve("etapa=piloto|parte=0") && serve("etapa=teste"));

        // download: 3 MB, corte a 50%, retomada
        byte[] b = new byte[3 * 1024 * 1024]; new Random(1).NextBytes(b); File.WriteAllBytes(Path.Combine(web, "g.zip"), b);
        m = Manifesto.Abrir(Assina(k1, Corpo("g.zip", b.Length, Win.Hex(b), 7, 13, "")), "mm-remoto");
        File.WriteAllText(Path.Combine(web, "controle.txt"), "cortar=50");
        bool caiu = false; try { Rede.Pacote(m, Stopwatch.StartNew()); } catch (SemRede) { caiu = true; }
        long parcial = new FileInfo(Directory.GetFiles(dados, "*.parcial")[0]).Length;
        Confere("queda a 50% guarda a parte (" + parcial / 1024 + " KB)", caiu && parcial > b.Length / 4);
        Stopwatch w = Stopwatch.StartNew(); string z = Rede.Pacote(m, Stopwatch.StartNew());
        double mbs = (b.Length - parcial) / 1048576.0 / w.Elapsed.TotalSeconds;
        Confere("retoma e completa, a " + mbs.ToString("0.00", CultureInfo.InvariantCulture) + " MB/s", File.ReadAllBytes(z).Length == b.Length && mbs <= 1.1);
        string ac = File.ReadAllText(Path.Combine(web, "acessos.txt")); Rede.Pacote(m, Stopwatch.StartNew());
        Confere("completo nao baixa de novo", ac == File.ReadAllText(Path.Combine(web, "acessos.txt")) && ac.Contains("de=" + parcial));
        b[9] ^= 1; File.WriteAllBytes(Path.Combine(web, "h.zip"), b); m = Manifesto.Abrir(Assina(k1, Corpo("h.zip", b.Length, m.Sha256.Replace(m.Sha256[0], m.Sha256[0] == 'a' ? 'b' : 'a'), 8, 14, "")), "mm-remoto");
        Confere("soma errada recusa e apaga", Recusou(delegate { Rede.Pacote(m, Stopwatch.StartNew()); }) != null && Directory.GetFiles(dados, "pacote-*").Length == 0);
        Confere("404 nao e erro", Rede.ArquivoDeVersao("nada.txt") == null);

        // montar a pasta nova
        Func<string, string, string, string> pacote = delegate(string nome, string entrada, string serie)
        {
            string p = Path.Combine(t, nome); File.Delete(p);
            using (ZipArchive za = ZipFile.Open(p, ZipArchiveMode.Create))
            {
                using (StreamWriter sw = new StreamWriter(za.CreateEntry("data/flutter_assets/assets/mm_serie.txt").Open())) sw.Write(serie);
                za.CreateEntryFromFile(a[5], "MMRemoto.exe");
                using (StreamWriter sw = new StreamWriter(za.CreateEntry("modo.txt").Open())) sw.Write("semconexao");
                if (entrada != "") using (StreamWriter sw = new StreamWriter(za.CreateEntry(entrada).Open())) sw.Write("x");
            }
            return p;
        };
        MMRemoto.Preparar(pacote("a.zip", "", "13"), Manifesto.Abrir(Assina(k1, Corpo("g.zip", 1, sha0, 7, 13, "")), "mm-remoto"));
        Confere("pasta nova montada", MMRemoto.Serie(MMRemoto.Nova) == 13);
        m = Manifesto.Abrir(Assina(k1, Corpo("g.zip", 1, sha0, 7, 13, "")), "mm-remoto");
        foreach (string e in new[] { "../../fugiu.txt", "C:/fugiu.txt", "/fugiu.txt", "a:b.txt" })
            Confere("pacote com '" + e + "' recusado", Recusou(delegate { MMRemoto.Preparar(pacote("b.zip", e, "13"), m); }) != null && Directory.GetFiles(t, "fugiu*", SearchOption.AllDirectories).Length == 0);
        Confere("serie diferente da anunciada", Recusou(delegate { MMRemoto.Preparar(pacote("c.zip", "", "12"), m); }) != null);
        for (int i = 0; i < 4000; i++) Reg.Diz(new string('x', 300));
        long tot = 0; foreach (string f in Directory.GetFiles(dados, "registro*")) tot += new FileInfo(f).Length;
        Confere("registro limitado (" + tot / 1024 + " KB)", tot <= 200 * 1024);
        Console.WriteLine("Falhas: " + falhas); return falhas == 0 ? 0 : 1;
    }
}
