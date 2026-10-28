using System;
using System.Text;
using VehicleVision.Internal.Cores.Basic;
using Xunit;

namespace VehicleVision.Internal.Cores.Tests;

public class Test03_RuntimeCompatibility : IClassFixture<CoresLibUnitTestFixtureInstance>
{
    public Test03_RuntimeCompatibility()
    {
        CoresLibUnitTestShared.Init();
    }

    [Fact]
    public void DeploymentIncludesCertificateAndCookieLoginView()
    {
        var assembly = typeof(CertificateStore).Assembly;
        var provider = new Microsoft.Extensions.FileProviders.ManifestEmbeddedFileProvider(assembly);
        var resource = provider.GetFileInfo("Basic/ResourceRoot/SampleDefaultCert/SampleDefaultCert.p12");
        Assert.True(resource.Exists);
        using var input = resource.CreateReadStream();
        using var data = new System.IO.MemoryStream();
        input.CopyTo(data);
        var certificate = new CertificateStore(data.ToArray());
        Assert.NotNull(certificate.PrimaryCertificate);
        var views = new Microsoft.AspNetCore.Razor.Hosting.RazorCompiledItemLoader().LoadItems(assembly);
        Assert.Contains(views, x => x.Identifier == "/Views/EasyCookieAuth/Index.cshtml");
    }

    [Theory]
    [InlineData("")]
    [InlineData("roundtrip-password")]
    public void Pkcs12PreservesCertificateAndPrivateKey(string password)
    {
        var original = DevTools.TestSampleCert.PkiCertificateStore;
        var exported = original.ExportPkcs12(password);
        var imported = new CertificateStore(exported.Span, password);

        Assert.Equal(original.PrimaryCertificate.CertData.GetEncoded(), imported.PrimaryCertificate.CertData.GetEncoded());
        Assert.True(original.PrimaryPrivateKey.PublicKey.Equals(imported.PrimaryPrivateKey.PublicKey));
    }

    [Fact]
    public void CertificateRequestPreservesSubjectAlternativeName()
    {
        var key = DevTools.TestSampleCert.PkiCertificateStore.PrimaryPrivateKey;
        var options = new CertificateOptions(key.Algorithm, CertificateOptionsType.ServerCertificate, cn: "localhost");
        var csr = new Csr(key, options);
        var request = new Org.BouncyCastle.Pkcs.Pkcs10CertificationRequest(csr.ExportDer().ToArray());

        Assert.True(request.Verify());
        Assert.Contains("localhost", request.GetCertificationRequestInfo().Subject.ToString());
        Assert.NotNull(request.GetRequestedExtensions().GetExtension(Org.BouncyCastle.Asn1.X509.X509Extensions.SubjectAlternativeName));
    }

}
