using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Tabelas de resultados nas unidades de exibição: trocar as unidades refaz os números e os títulos das colunas.
public sealed class ResultTablesUnitsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Tables_follow_the_display_units()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Units = new DisplayUnits(ForceUnit.KiloNewton, LengthUnit.Meter, LengthUnit.Meter);
        _s.Vm.RunAnalysisNow();
        _s.Vm.Registry.Run("results.tables");
        var t = _s.Vm.ResultTables!;
        var fz = t.Reactions[0].Values[2];
        var uz = t.Displacements.First(r => r.Values[2] != 0).Values[2];
        var id = t.Displacements.First(r => r.Values[2] != 0).Id;
        Assert.Equal("Fz (kN)", t.Headers(ResultTable.Reactions)[2]);

        _s.Vm.Units = new DisplayUnits(ForceUnit.TonneForce, LengthUnit.Centimeter, LengthUnit.Millimeter);
        Assert.Equal(fz / DisplayUnits.StandardGravity, t.Reactions[0].Values[2], 9);
        Assert.Equal(uz * 1000, t.Displacements.Single(r => r.Id == id).Values[2], 9);
        Assert.Equal(new[] { "Fx (tf)", "Fy (tf)", "Fz (tf)", "Mx (tf·cm)", "My (tf·cm)", "Mz (tf·cm)" }, t.Headers(ResultTable.Reactions));
        Assert.Equal("rx (rad)", t.Headers(ResultTable.Displacements)[3]);
        Assert.Equal("x (cm)", t.PositionHeader);
    }
}
