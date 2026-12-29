// So para TESTE: um "MMRemoto.exe" ruim. modo.txt ao lado: cai (servico cai em 10 s) ou semconexao (fica de pe, mas nao conecta).
using System; using System.Diagnostics; using System.IO; using System.ServiceProcess; using System.Threading;
class Falso : ServiceBase
{
    static string modo;
    static int Main(string[] a)
    {
        string dir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
        modo = File.ReadAllText(Path.Combine(dir, "modo.txt")).Trim();
        string c = a.Length > 0 ? a[0] : "";
        if (c == "--version") Console.WriteLine("1.5.5");
        else if (c == "--build-date") Console.WriteLine("2026-12-29 00:00");
        else if (c == "--get-id") Console.WriteLine(File.ReadAllText(@"C:\mmteste\id.txt").Trim());
        else if (c == "--service") Run(new Falso { ServiceName = "MMRemoto" });
        return 0;
    }
    protected override void OnStart(string[] a) { if (modo == "cai") new Thread(delegate() { Thread.Sleep(10000); Environment.Exit(1); }).Start(); }
    protected override void OnStop() { }
}
