namespace NovelStudio.Speaker.Tests;

public class AddressTests
{
    [Theory]
    [InlineData("Novel-Studio-Speaker_studio.example.com.exe", "https://studio.example.com")]
    [InlineData("Novel-Studio-Speaker_studio.example.com+8443.exe", "https://studio.example.com:8443")]
    [InlineData("Novel-Studio-Speaker_studio.example.com+443.exe", "https://studio.example.com")]
    [InlineData("Novel-Studio-Speaker_Studio.Example.com (1).exe", "https://studio.example.com")]
    [InlineData("Novel-Studio-Speaker_studio.example.com+8443 (2) (1).exe", "https://studio.example.com:8443")]
    [InlineData("Novel-Studio-Speaker_localhost+8080.exe", "http://localhost:8080")]
    [InlineData("Novel-Studio-Speaker_127.0.0.1+5000.exe", "http://127.0.0.1:5000")]
    [InlineData("Novel-Studio-Speaker_192.0.2.7.exe", "https://192.0.2.7")]
    [InlineData(@"C:\Downloads\Novel-Studio-Speaker_studio.example.com.exe", "https://studio.example.com")]
    public void The_address_is_in_the_name(string file, string address) => Assert.Equal(address, Address.FromFileName(file));

    [Theory]
    [InlineData(null)]
    [InlineData("Novel-Studio-Speaker.exe")]
    [InlineData("NovelStudioSpeaker.exe")]
    [InlineData("Novel-Studio-Speaker (1).exe")]
    [InlineData("Novel-Studio-Speaker_user@studio.example.com.exe")]
    [InlineData("Novel-Studio-Speaker_studio.example.com@evil.example.exe")]
    [InlineData("Novel-Studio-Speaker_studio.example.com%2F.exe")]
    [InlineData("Novel-Studio-Speaker_studio..example.com.exe")]
    [InlineData("Novel-Studio-Speaker_.example.com.exe")]
    [InlineData("Novel-Studio-Speaker_studio.example.com..exe")]
    [InlineData("Novel-Studio-Speaker_studio.example.com+99999.exe")]
    [InlineData("Novel-Studio-Speaker_studio.example.com+0.exe")]
    [InlineData("Novel-Studio-Speaker_12345.exe")]
    [InlineData("Other_studio.example.com.exe")]
    public void Anything_else_is_no_address(string? file) => Assert.Null(Address.FromFileName(file));

    [Theory]
    [InlineData("studio.example.com", "https://studio.example.com")]
    [InlineData(" https://Studio.example.com/ ", "https://studio.example.com")]
    [InlineData("localhost:8080", "http://localhost:8080")]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080")]
    [InlineData("http://[::1]:8080", "http://[::1]:8080")]
    public void A_typed_address(string typed, string address) => Assert.Equal(address, Address.Parse(typed));

    [Theory]
    [InlineData("")]
    [InlineData("http://studio.example.com")]
    [InlineData("ftp://studio.example.com")]
    [InlineData("https://user@studio.example.com")]
    [InlineData("https://user:pw@studio.example.com")]
    [InlineData("https://studio.example.com/path")]
    [InlineData("https://studio.example.com?x=1")]
    [InlineData("https://studio.example.com#x")]
    [InlineData("studio example.com")]
    [InlineData(@"https:\\studio.example.com")]
    [InlineData("http://localhost.example.com")]
    public void A_typed_address_that_is_refused(string typed) => Assert.Null(Address.Parse(typed));
}
