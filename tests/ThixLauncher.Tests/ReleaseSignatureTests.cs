using System.Text;
using ThixLauncher.Core.Infrastructure;

namespace ThixLauncher.Tests;

/// <summary>
/// The release signature of the personal apps (docs/PERSONAL-APPS.md §4.7): the statement, the check with a compiled-in key, and that
/// tools/release-signing.js and the launcher agree (a fixed vector the script made with a key that was thrown away – no Node at test time).
/// </summary>
public sealed class ReleaseSignatureTests
{
    // made with: node tools/release-signing.js new / sign --app thixlab --channel release --version 0.3.7-20261130 --platform win-x64
    //            --file ThixLabSetup.exe --sha256 3a7bd3e2…4f1b (the private key was deleted at once)
    private const string VectorKid = "lyTegN8LRUotbKiCZm-GCdWJIwJkLv9kQpBIuVPKYpE";
    private const string VectorX = "PruN17uDp6tXb2CxT15UfinpWyiaDaXKpyesMJfWbXQ";
    private const string VectorY = "pbfsIHrgH_WByTv3pWtImZEDbOv0uZhya0We_4E5qFY";
    private const string VectorSignature = "lNobfdHqW0gjWj5ubBSve1i-hTqOcvAnaRezdB5T2rd7LCAQulcepHapmKjzIM8wtNQKETDwYKMpsU84I18kfw";
    private const string Sha = "3a7bd3e2360a3d29eea436fcfb7e44c735d117c42d1c1835420b6b9942dd4f1b";

    private static readonly string[] Fields = ["thixlab", "release", "0.3.7-20261130", "win-x64", "ThixLabSetup.exe", Sha];

    [Fact]
    public void The_statement_is_the_seven_lines_without_a_line_break_at_the_end()
    {
        var statement = ReleaseSignature.Statement("thixlab", "release", "0.3.7-20261130", "win-x64", "ThixLabSetup.exe", Sha);
        Assert.Equal($"thix-release-v1\nthixlab\nrelease\n0.3.7-20261130\nwin-x64\nThixLabSetup.exe\n{Sha}", Encoding.UTF8.GetString(statement));
    }

    [Fact]
    public void The_signature_of_the_script_is_taken_and_every_changed_field_is_refused()
    {
        try
        {
            ReleaseSignature.KeysForTests = new Dictionary<string, (string X, string Y)> { [VectorKid] = (VectorX, VectorY) };
            Assert.Equal(VectorKid, ReleaseSignature.Thumbprint(VectorX, VectorY));
            Assert.True(Verify(Fields, VectorSignature, VectorKid));

            // each of the six values of the statement changed: refused
            string[] changed = ["thixbeta", "nightly", "0.3.8-20261130", "osx-arm64", "ThixLabSetup2.exe", new string('0', 64)];
            for (var index = 0; index < Fields.Length; index++)
            {
                var fields = Fields.ToArray();
                fields[index] = changed[index];
                Assert.False(Verify(fields, VectorSignature, VectorKid), $"field {index} changed was taken");
            }

            // a changed signature, an unknown key, malformed values
            Assert.False(Verify(Fields, "A" + VectorSignature[1..], VectorKid));
            Assert.False(Verify(Fields, VectorSignature, "A" + VectorKid[1..]));
            Assert.False(Verify(Fields, VectorSignature + "A", VectorKid));
            Assert.False(Verify(Fields, null, VectorKid));
            Assert.False(Verify(Fields, VectorSignature, null));
            Assert.False(Verify(Fields, VectorSignature.Replace('-', '+'), VectorKid));

            // without a trusted key nothing is taken (the state until the owner made the key)
            ReleaseSignature.KeysForTests = new Dictionary<string, (string X, string Y)>();
            Assert.False(Verify(Fields, VectorSignature, VectorKid));
        }
        finally
        {
            ReleaseSignature.KeysForTests = null;
        }
    }

    [Fact]
    public void Every_compiled_in_release_key_is_named_by_its_thumbprint()
    {
        // holds while Keys is empty and after the owner added the line of "node tools/release-signing.js new"
        Assert.DoesNotContain(VectorKid, ReleaseSignature.Keys.Keys); // the key of the vector was thrown away: it is never trusted
        foreach (var (kid, (x, y)) in ReleaseSignature.Keys)
        {
            Assert.True(ReleaseSignature.IsBase64Url(kid, ReleaseSignature.KeyIdLength), $"{kid}: not a key id");
            Assert.Equal(32, ReleaseSignature.FromBase64Url(x).Length);
            Assert.Equal(32, ReleaseSignature.FromBase64Url(y).Length);
            Assert.Equal(kid, ReleaseSignature.Thumbprint(x, y));
        }
    }

    [Fact]
    public void A_key_whose_id_is_not_its_thumbprint_is_not_trusted()
    {
        try
        {
            ReleaseSignature.KeysForTests = new Dictionary<string, (string X, string Y)> { [VectorKid] = (VectorY, VectorX) };
            Assert.False(Verify(Fields, VectorSignature, VectorKid));
        }
        finally
        {
            ReleaseSignature.KeysForTests = null;
        }
    }

    [Fact]
    public void The_sample_release_key_signs_what_the_launcher_checks()
    {
        try
        {
            ReleaseSignature.KeysForTests = SampleStore.ReleaseKeys;
            var signature = ReleaseSignature.Sign(SampleStore.ReleaseKey, "thixlab", "nightly", "nightly-9-20261130", "osx-arm64", "ThixLab-macOS-arm64.zip", Sha);
            var kid = SampleStore.ReleaseKeys.Keys.Single();
            Assert.Equal(ReleaseSignature.SignatureLength, signature.Length);
            Assert.Equal(ReleaseSignature.KeyIdLength, kid.Length);
            Assert.True(ReleaseSignature.Verify("thixlab", "nightly", "nightly-9-20261130", "osx-arm64", "ThixLab-macOS-arm64.zip", Sha, signature, kid));
            Assert.False(ReleaseSignature.Verify("thixlab", "release", "nightly-9-20261130", "osx-arm64", "ThixLab-macOS-arm64.zip", Sha, signature, kid));
        }
        finally
        {
            ReleaseSignature.KeysForTests = null;
        }
    }

    private static bool Verify(string[] fields, string? signature, string? kid) =>
        ReleaseSignature.Verify(fields[0], fields[1], fields[2], fields[3], fields[4], fields[5], signature, kid);
}
