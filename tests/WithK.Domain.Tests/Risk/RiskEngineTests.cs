using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Risk;

public class RiskEngineTests
{
    [Fact]
    public void Worst_factor_decides_without_compensation()
    {
        RiskFactor F(RiskLevel l) => new("x", l, "x");
        Assert.Equal(RiskLevel.Low, RiskEngine.Level([]));
        Assert.Equal(RiskLevel.High, RiskEngine.Level([F(RiskLevel.Low), F(RiskLevel.High), F(RiskLevel.Medium)]));
    }

    [Theory]
    [InlineData(Confidence.High, RiskLevel.Low, Confidence.High)]
    [InlineData(Confidence.High, RiskLevel.Medium, Confidence.Moderate)]
    [InlineData(Confidence.Low, RiskLevel.Medium, Confidence.Low)]
    [InlineData(Confidence.High, RiskLevel.High, Confidence.Low)]
    [InlineData(Confidence.High, RiskLevel.Blocked, null)]
    public void Confidence_is_limited_by_risk(Confidence maximum, RiskLevel risk, Confidence? expected) =>
        Assert.Equal(expected, RiskEngine.Limit(maximum, risk));
}
