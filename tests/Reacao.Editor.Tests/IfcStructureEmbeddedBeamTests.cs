using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga embutida sobre portas e janelas, com o pré-dimensionamento da frente Concreto: h = 11,5 % do vão arredondado a
/// 5 cm para viga central (Pelizaro e Cunha, Horizonte Científico (UFU), 2017, Tabela 15).
/// </summary>
public sealed class IfcStructureEmbeddedBeamTests
{
    [Fact]
    public void Vao_da_viga_embutida_cabe_na_folga_sobre_a_porta()
    {
        // 4,30 m → 0,4945 → 50 cm cabe em 0,50 m de folga; 4,35 m → 0,500 25 → 55 cm não cabe.
        Assert.Equal(4.30, IfcStructureProposal.SpanFor(0.50), 6);
        Assert.True(double.IsPositiveInfinity(IfcStructureProposal.SpanFor(double.PositiveInfinity)));
        Assert.True(double.IsPositiveInfinity(IfcStructureProposal.SpanFor(0.10))); // abaixo da viga mínima: não dá para embutir
    }

    [Fact]
    public void Viga_que_desce_sobre_a_porta_vira_aviso()
    {
        // viga de borda de 7 m com pilar nas pontas: h = 10,5 %·7 = 0,735 → 75 cm (Tabela 15, periférica), folga de 40 cm
        var beam = new IfcProposedBeam("Térreo", 0, 0, 7, 0, 3, 0.19) { Clearance = 0.40 };
        IfcProposedColumn C(double x) => new("Térreo", x, 0, 0, 3);
        var layout = new IfcStructureLayout([C(0), C(7)], [beam], [], []);
        var warnings = new List<string>();
        var ops = IfcStructureProposal.Build(new ModelDocument(), layout, IfcStructureChoice.Concrete, preSize: true, warnings: warnings).Operations;
        Assert.Equal("Ret 19x75", ops.OfType<AddMemberOp>().Single(m => m.Funcao == "viga").Secao);
        Assert.Contains("Viga de 75 cm do Térreo", Assert.Single(warnings), StringComparison.Ordinal);
    }
}
