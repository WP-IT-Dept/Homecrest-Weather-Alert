using HomecrestWeatherAlert.Services;

namespace HomecrestWeatherAlert.Tests;

public class SmsOptInKeywordsTests
{
    [Theory]
    [InlineData("START", true)]
    [InlineData("start", true)]
    [InlineData("Start", true)]
    [InlineData("UNSTOP", true)]
    [InlineData("YES", true)]
    [InlineData("yes!", true)]
    [InlineData("  START  ", true)]
    [InlineData("PLEASE START", false)]
    [InlineData("STOP", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsOptIn_recognizes_common_keywords(string? body, bool expected)
    {
        Assert.Equal(expected, SmsOptInKeywords.IsOptIn(body));
    }
}
