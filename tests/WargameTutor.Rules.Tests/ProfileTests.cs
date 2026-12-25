namespace WargameTutor.Rules.Tests;

public class ProfileTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void WeaponProfile_ShouldRejectSkillOutsideTwoToSix(int skill)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WeaponProfile("rifle", 24, 1, skill, 4, 0, 1)
        );
    }

    [Fact]
    public void WeaponProfile_ShouldRejectPositiveArmourPenetration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WeaponProfile("rifle", 24, 1, 4, 4, 1, 1)
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void ModelProfile_ShouldRejectSaveOutsideTwoToSix(int save)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelProfile(3, save, null, 1, 32f));
    }

    [Fact]
    public void ModelProfile_ShouldRejectNonFiniteBase()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ModelProfile(3, 5, null, 1, float.NaN)
        );
    }
}
