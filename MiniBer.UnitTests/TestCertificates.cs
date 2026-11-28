using System.Security.Cryptography.X509Certificates;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// The test certificate: self-signed, generated once by .NET (CertificateRequest, RSA 2048, SHA-256),
    /// subject "CN=MiniBer Test, O=MiniBer, C=IT", BasicConstraints cA (critical), KeyUsage
    /// digitalSignature and keyCertSign (critical), valid from 2026-11-28 to 2036-11-28.
    /// </summary>
    /// <remarks>
    /// A file instead of a certificate made at each run: CertificateRequest doesn't exist on
    /// .NET Framework 4.6.2, and a fixed certificate makes the tests deterministic.
    /// </remarks>
    internal static class TestCertificates
    {
        internal static byte[] SelfSignedDer() =>
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "SelfSigned.cer"));

        internal static X509Certificate2 SelfSigned() =>
#if NET9_0_OR_GREATER
            X509CertificateLoader.LoadCertificate(SelfSignedDer());
#else
            new(SelfSignedDer());
#endif
    }
}
