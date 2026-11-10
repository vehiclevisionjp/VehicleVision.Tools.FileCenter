// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
namespace VehicleVision.Internal.vFileCenter.Tests;

// Test-only authenticator signs real WebAuthn responses. Production always uses the native verifier.
internal sealed class SyntheticPasskey : IDisposable
{
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public byte[] Id { get; } = RandomNumberGenerator.GetBytes(32);
    private uint counter;
    public string Create(string options, string origin = "https://filecenter.example.invalid", bool uv = true)
    {
        var challenge = JsonDocument.Parse(options).RootElement.GetProperty("challenge").GetString();
        var rp = JsonDocument.Parse(options).RootElement.GetProperty("rp").GetProperty("id").GetString()!;
        var point = key.ExportParameters(false).Q;
        var cose = Join([0xa5, 1, 2, 3, 0x26, 0x20, 1, 0x21], Bytes(point.X!), [0x22], Bytes(point.Y!));
        var head = AuthenticatorData(rp, (byte)(uv ? 0x45 : 0x41), 0);
        var len = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)Id.Length);
        var authData = Join(head, new byte[16], len, Id, cose);
        var attestation = Join([0xa3], Text("fmt"), Text("none"), Text("attStmt"), [0xa0], Text("authData"), Bytes(authData));
        return JsonSerializer.Serialize(new { id = B64(Id), rawId = B64(Id), type = "public-key", authenticatorAttachment = "platform", clientExtensionResults = new { }, response = new { attestationObject = B64(attestation), clientDataJSON = B64(ClientData("webauthn.create", challenge!, origin)), transports = new[] { "internal" } } });
    }
    public string Assert(string options, string userId, string origin = "https://filecenter.example.invalid", bool uv = true, string? rpOverride = null, bool corrupt = false)
    {
        var parsed = JsonDocument.Parse(options).RootElement;
        var client = ClientData("webauthn.get", parsed.GetProperty("challenge").GetString()!, origin);
        var auth = AuthenticatorData(rpOverride ?? parsed.GetProperty("rpId").GetString()!, (byte)(uv ? 5 : 1), ++counter);
        var signature = key.SignData(Join(auth, SHA256.HashData(client)), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        if (corrupt) signature[^1] ^= 1;
        return JsonSerializer.Serialize(new { id = B64(Id), rawId = B64(Id), type = "public-key", clientExtensionResults = new { }, response = new { authenticatorData = B64(auth), clientDataJSON = B64(client), signature = B64(signature), userHandle = B64(Encoding.UTF8.GetBytes(userId)) } });
    }
    private static byte[] ClientData(string type, string challenge, string origin) => JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin, crossOrigin = false });
    private static byte[] AuthenticatorData(string rp, byte flags, uint count) { var bytes = new byte[37]; SHA256.HashData(Encoding.UTF8.GetBytes(rp)).CopyTo(bytes, 0); bytes[32] = flags; BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(33), count); return bytes; }
    private static byte[] Join(params byte[][] chunks) => chunks.SelectMany(x => x).ToArray();
    private static string B64(byte[] bytes) => WebEncoders.Base64UrlEncode(bytes);
    private static byte[] Text(string text) => Encoded(3, Encoding.UTF8.GetBytes(text));
    private static byte[] Bytes(byte[] bytes) => Encoded(2, bytes);
    private static byte[] Encoded(int type, byte[] bytes) => Join(bytes.Length < 24 ? [(byte)((type << 5) | bytes.Length)] : bytes.Length < 256 ? [(byte)((type << 5) | 24), (byte)bytes.Length] : [(byte)((type << 5) | 25), (byte)(bytes.Length >> 8), (byte)bytes.Length], bytes);
    public void Dispose() => key.Dispose();
}
