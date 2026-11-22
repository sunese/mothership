using System.Text;

namespace Mothership.BlobStore.Tests;

public class BlobIdTests
{
    [Fact]
    public void FromContent_is_the_sha256_of_the_bytes()
    {
        // SHA-256 of "abc", from FIPS 180-2 appendix B.1.
        var id = BlobId.FromContent("abc"u8);

        Assert.Equal("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", id.ToString());
    }

    [Fact]
    public void Parse_round_trips_ToString()
    {
        var id = BlobId.FromContent(Encoding.UTF8.GetBytes("hello"));

        Assert.Equal(id, BlobId.Parse(id.ToString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")] // no prefix
    [InlineData("sha1:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("sha256:BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")] // upper case
    [InlineData("sha256:ba7816bf")] // too short
    [InlineData("sha256:../../../../../../../../../../../../../../../../etc/passwd")]
    [InlineData("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015a/")]
    public void TryParse_rejects_anything_but_prefixed_lowercase_hex(string? value)
    {
        Assert.False(BlobId.TryParse(value, out _));
    }

    [Fact]
    public void Parse_throws_on_invalid_input()
    {
        Assert.Throws<FormatException>(() => BlobId.Parse("sha256:nope"));
    }
}
