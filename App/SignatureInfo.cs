using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace AlpUDF;

/// <summary>sign.sgn (CMS/PKCS#7 SignedData) icindeki imzacilar. Yalnizca bilgi amaclidir; belge gercekligi UYAP dogrulama koduyla kontrol edilir.</summary>
sealed record Signer(string Name, string Issuer, DateTime? SignedAt, DateTime ValidFrom, DateTime ValidTo, string Serial);

static class SignatureInfo
{
    public static List<Signer> Parse(byte[] data)
    {
        var list = new List<Signer>();
        var cms = new SignedCms();
        cms.Decode(data);
        foreach (var si in cms.SignerInfos)
        {
            var c = si.Certificate;
            if (c is null) continue;
            DateTime? at = null;
            foreach (var a in si.SignedAttributes)
                if (a.Oid.Value == "1.2.840.113549.1.9.5" && a.Values.Count > 0)
                    at = new Pkcs9SigningTime(a.Values[0].RawData).SigningTime.ToLocalTime();
            list.Add(new Signer(
                c.GetNameInfo(X509NameType.SimpleName, false),
                c.GetNameInfo(X509NameType.SimpleName, true),
                at, c.NotBefore, c.NotAfter, c.SerialNumber));
        }
        return list;
    }
}
