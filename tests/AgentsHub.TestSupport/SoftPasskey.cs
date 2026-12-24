using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentsHub.TestSupport;

/// <summary>
///     A P-256 software authenticator: the credential JSON a browser posts for WebAuthn options ("none" attestation, user
///     present
///     and verified, not backup eligible, the sign count incremented per assertion).
/// </summary>
public sealed class SoftPasskey : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte AttestedData = 0x40;

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private uint _signCount;

    [SuppressMessage("Performance", "CA1819", Justification = "the raw credential id the tests look up")]
    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(16);

    public string? UserHandle { get; private set; }

    public void Dispose()
    {
        _key.Dispose();
    }

    public string CreateAttestation(string optionsJson, string origin)
    {
        var options = Options(optionsJson);
        UserHandle = options["user"]?["id"]?.GetValue<string>();
        var rpId = options["rp"]?["id"]?.GetValue<string>() ?? new Uri(origin).Host;
        var clientData = ClientData("webauthn.create", options, origin);

        var p = _key.ExportParameters(false);
        var cose = new CborWriter(CborConformanceMode.Lax);
        cose.WriteStartMap(5);
        cose.WriteInt32(1);
        cose.WriteInt32(2); // kty: EC2
        cose.WriteInt32(3);
        cose.WriteInt32(-7); // alg: ES256
        cose.WriteInt32(-1);
        cose.WriteInt32(1); // crv: P-256
        cose.WriteInt32(-2);
        cose.WriteByteString(p.Q.X!);
        cose.WriteInt32(-3);
        cose.WriteByteString(p.Q.Y!);
        cose.WriteEndMap();

        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)CredentialId.Length);
        byte[] authData =
        [
            .. AuthData(rpId, UserPresent | UserVerified | AttestedData), .. new byte[16], .. length, .. CredentialId,
            .. cose.Encode()
        ];

        var attestation = new CborWriter(CborConformanceMode.Lax);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString("none");
        attestation.WriteTextString("attStmt");
        attestation.WriteStartMap(0);
        attestation.WriteEndMap();
        attestation.WriteTextString("authData");
        attestation.WriteByteString(authData);
        attestation.WriteEndMap();

        return Credential(new JsonObject
        {
            ["clientDataJSON"] = Base64Url.EncodeToString(clientData),
            ["attestationObject"] = Base64Url.EncodeToString(attestation.Encode()),
            ["transports"] = new JsonArray("internal")
        });
    }

    public string CreateAssertion(string optionsJson, string origin)
    {
        var options = Options(optionsJson);
        var rpId = options["rpId"]?.GetValue<string>() ?? new Uri(origin).Host;
        var clientData = ClientData("webauthn.get", options, origin);
        _signCount++;
        var authData = AuthData(rpId, UserPresent | UserVerified);
        var signature = _key.SignData([.. authData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
        return Credential(new JsonObject
        {
            ["clientDataJSON"] = Base64Url.EncodeToString(clientData),
            ["authenticatorData"] = Base64Url.EncodeToString(authData),
            ["signature"] = Base64Url.EncodeToString(signature),
            ["userHandle"] = UserHandle
        });
    }

    private byte[] AuthData(string rpId, int flags)
    {
        var count = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(count, _signCount);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), (byte)flags, .. count];
    }

    private static JsonNode Options(string json)
    {
        return JsonNode.Parse(json) ?? throw new ArgumentException("no options JSON", nameof(json));
    }

    private static byte[] ClientData(string type, JsonNode options, string origin)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject
        {
            ["type"] = type,
            ["challenge"] = options["challenge"]?.GetValue<string>() ??
                            throw new ArgumentException("the options carry no challenge", nameof(options)),
            ["origin"] = origin,
            ["crossOrigin"] = false
        });
    }

    private string Credential(JsonObject response)
    {
        var id = Base64Url.EncodeToString(CredentialId);
        return new JsonObject
        {
            ["id"] = id,
            ["rawId"] = id,
            ["type"] = "public-key",
            ["response"] = response,
            ["clientExtensionResults"] = new JsonObject(),
            ["authenticatorAttachment"] = "platform"
        }.ToJsonString();
    }
}