// So para TESTE: gera chave descartavel e assina arquivos de versao. A chave de verdade nao usa este programa.
using System; using System.IO; using System.Security.Cryptography;
static class Assinador
{
    static int Main(string[] a)
    {
        if (a[0] == "chave")
        {
            CngKeyCreationParameters p = new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport };
            using (CngKey k = CngKey.Create(CngAlgorithm.ECDsaP256, null, p))
            {
                File.WriteAllBytes(a[1], k.Export(CngKeyBlobFormat.EccPrivateBlob));
                Console.WriteLine(Convert.ToBase64String(k.Export(CngKeyBlobFormat.EccPublicBlob)));
            }
            return 0;
        }
        byte[] corpo = File.ReadAllBytes(a[2]);
        using (CngKey k = CngKey.Import(File.ReadAllBytes(a[1]), CngKeyBlobFormat.EccPrivateBlob))
        using (ECDsaCng e = new ECDsaCng(k))
        {
            e.HashAlgorithm = CngAlgorithm.Sha256;
            byte[] topo = System.Text.Encoding.ASCII.GetBytes("MM1 " + Convert.ToBase64String(e.SignData(corpo)) + "\n");
            using (FileStream f = File.Create(a[3])) { f.Write(topo, 0, topo.Length); f.Write(corpo, 0, corpo.Length); }
        }
        return 0;
    }
}
