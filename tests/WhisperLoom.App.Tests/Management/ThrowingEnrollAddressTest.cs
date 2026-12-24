using WhisperLoom.App.Management;

namespace WhisperLoom.App.Tests.Management;

/// <summary>Adressfeld des Beitreten-Dialogs und <c>join</c>: An <c>//\u202E</c> wirft .NET selbst, beim Dialog schon beim Tippen.</summary>
public class ThrowingEnrollAddressTest
{
    [Theory]
    [InlineData("//\u202E")]
    [InlineData("\\\\\u200E")]
    public void It_is_no_invitation_link(string text) => Assert.Null(JoinLink.TryParse(text));

    [Theory]
    [InlineData("//\u202E")]
    [InlineData("\\\\\u200E")]
    [InlineData("https://server\uFF1A8000")]
    [InlineData("https://fremd\uFF0Fserver.example")]
    public void It_is_refused_as_a_server(string text) => Assert.Equal((null, "Company_ServerInvalid"), EnrollInput.NormalizeServer(text));

    [Theory]
    [InlineData("//\u202E")]
    [InlineData("\\\\\u200E")]
    public void It_gets_no_hint_about_encryption(string text) => Assert.False(EnrollInput.IsUnencrypted(text));
}
