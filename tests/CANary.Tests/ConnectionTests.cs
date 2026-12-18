using CANary.Diagnostics;

namespace CANary.Tests;

public class ConnectionTests
{
    [Theory]
    [InlineData("04")]
    [InlineData("08")]
    [InlineData("0100\r04")]
    [InlineData("STPX")]
    [InlineData("ATZ")]
    [InlineData("")]
    public void Serial_boundary_rejects_unapproved_commands(string command)
    {
        Assert.Throws<ArgumentException>(() => SerialAdapter.Frame(command));
    }

    [Fact]
    public void Serial_boundary_terminates_the_approved_query_once()
    {
        Assert.Equal("0100\r", SerialAdapter.Frame("0100"));
    }

    [Theory]
    [InlineData(Scenario.WrongAdapter)]
    [InlineData(Scenario.NoResponse)]
    [InlineData(Scenario.BadFrame)]
    [InlineData(Scenario.Unplugged)]
    public void Failed_handshake_never_reports_connected(Scenario scenario)
    {
        using var ex = new SimulatedAdapter(scenario);
        Assert.ThrowsAny<IOException>(() => ex.Connect(CancellationToken.None));
        if (scenario == Scenario.WrongAdapter) Assert.Equal(["STDI"], ex.Commands);
    }

    [Fact]
    public void Mixed_frames_preserve_valid_modules_and_warn_about_incomplete_data()
    {
        using var ex = new SimulatedAdapter(Scenario.Partial);
        var result = ex.Connect(CancellationToken.None);
        Assert.True(result.Partial);
        Assert.Equal(["7E8"], result.Responders);
    }

    [Fact]
    public void Healthy_simulator_requires_a_valid_vehicle_reply()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var result = ex.Connect(CancellationToken.None);
        Assert.Equal("OBDLink EX r2.7.1", result.Adapter);
        Assert.Equal(["7E8", "7E9"], result.Responders);
        Assert.Equal(["STDI", "STI", "ATWS", "ATE0", "ATL0", "ATS1", "ATH1", "ATCAF1", "ATM0", "ATSP0", "0100"], ex.Commands);
    }
}
