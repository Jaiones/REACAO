using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Vento em faixas (formato 65): o memorial só dava o p médio do pano. No galpão IBLab a 90° com Cpi −0,3 o pano 1 tem
// +0,258, +0,132 e −0,044 kN/m² nas três zonas, média +0,075 (01/01/2027): quem assina precisa ver as faixas.
public sealed class MemorialWindBandsTests
{
    [Fact]
    public void Bands_table_shows_each_step_scaled_with_the_case()
    {
        var m = new StructuralModel();
        var wind = new LoadCase("Vento 90° Cpi -0.3") { WindOrigin = new WindCaseOrigin(90, -0.3) };
        // Faixas calculadas com média 0,15 e gravadas com 0,075: a carga escala junto (PanelLoad.At).
        wind.Add(new PanelLoad(1, 0.075, LoadDirection.LocalZ)
            { Bands = new PanelLoadBands(new Vector3(0, 1, 0), [new(0, 0.516), new(5, 0.264), new(10, -0.088)], 0.15) });
        wind.Add(new PanelLoad(2, 0.3, LoadDirection.LocalZ)); // uniforme: fora da tabela
        m.AddLoadCase(wind);

        var table = ProjectMemorial.BandsTable(m);

        var row = Assert.Single(table.Rows);
        Assert.Equal(["Vento 90° Cpi -0.3", "1", "+Y", "0: +0,258; 5: +0,132; 10: −0,044", "+0,075"], row);
    }
}
