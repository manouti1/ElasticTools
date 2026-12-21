using ElasticTools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ELKTests
{
    /// <summary>
    /// Covers the certificate-pinning comparison used by TrustedCertificateFingerprints. The helper is
    /// internal and reaches this assembly through the InternalsVisibleTo entry in ElasticTools.csproj.
    /// </summary>
    [TestClass]
    public class FingerprintPinningTests
    {
        private static string Sha256Of(X509Certificate2 certificate)
        {
            using var sha256 = SHA256.Create();
            return Convert.ToHexString(sha256.ComputeHash(certificate.RawData));
        }

        private static X509Certificate2 NewSelfSignedCertificate()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=elastictools-pinning-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        }

        [TestMethod]
        public void PinnedValueMatchesNetFrameworksOwnCertificateHash()
        {
            using var certificate = NewSelfSignedCertificate();

            // The wrapper hashes RawData because GetCertHash(HashAlgorithmName) is unavailable on
            // netstandard2.0. If that ever stops being the same value, pinning silently changes meaning.
            Assert.AreEqual(certificate.GetCertHashString(HashAlgorithmName.SHA256), Sha256Of(certificate));
        }

        [TestMethod]
        public void ColonSeparatedHexIsAccepted()
        {
            using var certificate = NewSelfSignedCertificate();
            var withColons = string.Join(":", Sha256Of(certificate).Chunk(2).Select(pair => new string(pair)));

            Assert.IsTrue(ELKWrapper<object>.HasTrustedFingerprint(certificate, new[] { withColons }));
        }

        [TestMethod]
        public void PlainHexWithDashesAndLowercaseIsAccepted()
        {
            using var certificate = NewSelfSignedCertificate();
            var withDashes = string.Join("-", Sha256Of(certificate).Chunk(2).Select(pair => new string(pair)))
                .ToLowerInvariant();

            Assert.IsTrue(ELKWrapper<object>.HasTrustedFingerprint(certificate, new[] { withDashes }));
        }

        [TestMethod]
        public void Base64IsAccepted()
        {
            using var certificate = NewSelfSignedCertificate();
            using var sha256 = SHA256.Create();
            var base64 = Convert.ToBase64String(sha256.ComputeHash(certificate.RawData));

            Assert.IsTrue(ELKWrapper<object>.HasTrustedFingerprint(certificate, new[] { base64 }));
        }

        [TestMethod]
        public void ADifferentCertificateIsRejected()
        {
            using var certificate = NewSelfSignedCertificate();
            using var other = NewSelfSignedCertificate();

            Assert.IsFalse(ELKWrapper<object>.HasTrustedFingerprint(certificate, new[] { Sha256Of(other) }));
        }

        [TestMethod]
        public void MalformedEntriesAreRejectedNotThrown()
        {
            using var certificate = NewSelfSignedCertificate();
            var pinned = new List<string> { null!, "", "   ", "not-a-fingerprint", Sha256Of(certificate).Substring(0, 63) };

            Assert.IsFalse(ELKWrapper<object>.HasTrustedFingerprint(certificate, pinned));
        }

        [TestMethod]
        public void AnyMatchingEntryInTheListIsAccepted()
        {
            using var certificate = NewSelfSignedCertificate();
            using var other = NewSelfSignedCertificate();

            Assert.IsTrue(ELKWrapper<object>.HasTrustedFingerprint(
                certificate, new[] { Sha256Of(other), Sha256Of(certificate) }));
        }

        [TestMethod]
        public void EmptyListPinsNothing()
        {
            using var certificate = NewSelfSignedCertificate();

            Assert.IsFalse(ELKWrapper<object>.HasTrustedFingerprint(certificate, Array.Empty<string>()));
        }
    }
}
