using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using VehicleVision.Internal.Cores.Basic;
using Xunit;

namespace VehicleVision.Internal.Cores.Tests;

public class Test05_ChaChaCompatibility : IClassFixture<CoresLibUnitTestFixtureInstance>
{
    public Test05_ChaChaCompatibility() => CoresLibUnitTestShared.Init();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EmptyAndNonEmptyBuffersMatchReference(bool emptyMessage, bool emptyAad)
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var nonce = Enumerable.Range(32, 12).Select(i => (byte)i).ToArray();
        ReadOnlyMemory<byte> message = emptyMessage ? default : Encoding.UTF8.GetBytes("日本語のテストデータ");
        ReadOnlyMemory<byte> aad = emptyAad ? default : Encoding.UTF8.GetBytes("associated data");
        var actual = ChaChaPoly.EasyEncrypt(message, key, nonce, aad).ToArray();

        var reference = new Org.BouncyCastle.Crypto.Modes.ChaCha20Poly1305();
        reference.Init(true, new AeadParameters(new KeyParameter(key), 128, nonce, aad.ToArray()));
        var expected = new byte[reference.GetOutputSize(message.Length)];
        int length = reference.ProcessBytes(message.ToArray(), 0, message.Length, expected, 0);
        length += reference.DoFinal(expected, length);
        Assert.Equal(expected, actual[..length]);
        Assert.Equal(nonce, actual[length..]);

        if (System.Security.Cryptography.ChaCha20Poly1305.IsSupported)
        {
            using var native = new System.Security.Cryptography.ChaCha20Poly1305(key);
            var ciphertext = new byte[message.Length];
            var tag = new byte[16];
            native.Encrypt(nonce, message.Span, ciphertext, tag, aad.Span);
            Assert.Equal(ciphertext.Concat(tag).ToArray(), expected);
        }

        Assert.Equal(message.ToArray(), ChaChaPoly.EasyDecrypt(actual, key, aad).Value.ToArray());
        actual[0] ^= 1;
        Assert.True(ChaChaPoly.EasyDecrypt(actual, key, aad).IsError);
    }

    [Fact]
    public void MatchesRfc8439Section282Vector()
    {
        var key = Convert.FromHexString("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f");
        var nonce = Convert.FromHexString("070000004041424344454647");
        var aad = Convert.FromHexString("50515253c0c1c2c3c4c5c6c7");
        var message = Encoding.ASCII.GetBytes("Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.");
        var expected = Convert.FromHexString("d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d63dbea45e8ca9671282fafb69da92728b1a71de0a9e060b2905d6a5b67ecd3b3692ddbd7f2d778b8c9803aee328091b58fab324e4fad675945585808b4831d7bc3ff4def08e4b7a9de576d26586cec64b61161ae10b594f09e26a7e902ecbd0600691");
        var actual = ChaChaPoly.EasyEncrypt(message, key, nonce, aad).ToArray();
        Assert.Equal(expected, actual[..expected.Length]);
        Assert.Equal(message, ChaChaPoly.EasyDecrypt(actual, key, aad).Value.ToArray());
    }
}
