namespace AgentsHub.Memory.Tests;

public class FactRefTests
{
    [Theory]
    [InlineData("F-1", 1)]
    [InlineData("F-311", 311)]
    public void Parse_DisplayId_GivesId(string text, long id)
    {
        Assert.Equal(id, FactRef.Parse(text).Id);
        Assert.Equal(text, FactRef.Parse(text).ToString());
    }

    [Theory]
    [InlineData("F-")]
    [InlineData("F-0")]
    [InlineData("F--3")]
    [InlineData("f-3")]
    [InlineData("DM-3")]
    [InlineData("F-3x")]
    [InlineData("F- 3")]
    public void Parse_AnythingElse_Refused(string text)
    {
        Assert.Throws<RefusedException>(() => FactRef.Parse(text));
    }
}