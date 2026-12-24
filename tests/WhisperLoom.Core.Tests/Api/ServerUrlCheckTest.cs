using WhisperLoom.Core.Api;
using static WhisperLoom.Core.Api.ServerUrlCheck;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>Auszug aus <c>api/ServerUrlCheckTest.kt</c> (nicht in der Soll-Liste, aber portierter Code braucht Tests).</summary>
public class ServerUrlCheckTest
{
    [Fact]
    public void PrivateAdressenErkannt()
    {
        foreach (var host in new[] { "localhost", "nas.local", "10.0.0.5", "172.16.1.1", "192.168.1.50", "100.64.0.1", "[::1]", "fd00::1", "169.254.1.1" })
        {
            Assert.True(IsPrivateHost(host), host);
        }
        foreach (var host in new[] { "", "api.openai.com", "8.8.8.8", "172.32.0.1", "100.128.0.1", "999.1.1.1" })
        {
            Assert.False(IsPrivateHost(host), host);
        }
    }

    [Fact]
    public void FehlerUndHinweise()
    {
        var custom = ProviderCatalog.Custom;
        Assert.Equal(new Problem(Severity.Error, MsgInvalid), Check(" ", custom));
        Assert.Equal(new Problem(Severity.Error, MsgScheme), Check("ftp://x/v1", custom));
        Assert.Equal(new Problem(Severity.Error, MsgHttpsRequired), Check("http://api.openai.com/v1", ProviderCatalog.OpenAi));
        Assert.Equal(new Problem(Severity.Warning, MsgPublicHttp), Check("http://example.com/v1", custom));
        Assert.Equal(new Problem(Severity.Warning, MsgV1), Check("http://192.168.1.5:8000", custom));
        Assert.Null(Check("http://192.168.1.5:8000/v1/", custom));
        Assert.Null(Check("https://api.openai.com/v1", ProviderCatalog.OpenAi));
        Assert.Null(Check("http://homeserver.lan:11434", ProviderCatalog.ById("ollama")));
    }

    /// <summary>Der Hinweis auf einen fehlenden Key nennt den Server, zu dem die Adresse wirklich führt.</summary>
    [Theory]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com")]
    [InlineData(" HTTPS://A.example:443/v1 ", "https://a.example")]
    [InlineData("http://a.example:8000/v1", "http://a.example:8000")]
    [InlineData("https://api.openai.com@fremd.example/v1", "https://fremd.example")]
    [InlineData("https://name:wort@fremd.example:8443/v1?x=1", "https://fremd.example:8443")]
    [InlineData("https://b\u00fccher.example/v1", "https://xn--bcher-kva.example")]
    [InlineData("http://[::1]:8000/v1", "http://[::1]:8000")]
    [InlineData("http://[fe80::1%25text]:8000/v1", "http://[fe80::1]:8000")]
    [InlineData("https://_.api.\u043Epenai.com/v1", "")]
    [InlineData("a.example/v1", "")]
    [InlineData("file:///C:/x", "")]
    [InlineData("///\u202E", "")]
    [InlineData("", "")]
    public void Der_Server_ohne_Nutzerteil(string url, string expected) => Assert.Equal(expected, ServerUrlCheck.ShownServer(url));
}
