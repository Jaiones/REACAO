using Reacao.Codes.Concrete;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga embutida sobre portas e janelas, com o pré-dimensionamento da frente Concreto: h = 11,5 % a 13,5 % do vão arredondado a
/// 5 cm (Pelizaro e Cunha, Horizonte Científico (UFU), 2017, Tabela 15).
/// </summary>
public sealed class IfcStructureEmbeddedBeamTests
{
    [Fact]
    public void Vao_da_viga_embutida_cabe_na_folga_sobre_a_porta()
    {
        // viga central que apoia outra, 13,5 %: 3,70 m → 0,4995 → 50 cm cabe em 0,50 m de folga; 3,75 m → 0,506 → 55 cm não cabe.
        Assert.Equal(3.70, IfcStructureProposal.SpanFor(0.50), 6);
        Assert.True(double.IsPositiveInfinity(IfcStructureProposal.SpanFor(double.PositiveInfinity)));
        Assert.True(double.IsPositiveInfinity(IfcStructureProposal.SpanFor(0.10))); // abaixo da viga mínima: não dá para embutir
    }

    [Theory]
    // viga de borda de 7 m com pilar nas pontas: h = 10,5 %·7 = 0,735 → 75 cm (Tabela 15, periférica). Com 42 cm de folga
    // ela desce a 40 cm (múltiplo de 5 cm abaixo da folga), com aviso; com 20 cm não cabe a viga mínima de 25 cm: só aviso.
    [InlineData(0.42, "Ret 19x40", "ficou com 40 cm, e não os 75 cm")]
    [InlineData(0.20, "Ret 19x75", "Viga de 75 cm do Térreo")]
    public void Viga_mais_alta_que_a_folga_sobre_a_porta_desce_ate_ela(double clearance, string section, string warning)
    {
        var beam = new IfcProposedBeam("Térreo", 0, 0, 7, 0, 3, 0.19) { Clearance = clearance };
        IfcProposedColumn C(double x) => new("Térreo", x, 0, 0, 3);
        var layout = new IfcStructureLayout([C(0), C(7)], [beam], [], []);
        var warnings = new List<string>();
        var ops = IfcStructureProposal.Build(new ModelDocument(), layout, IfcStructureChoice.Concrete, preSize: true, warnings: warnings).Operations;
        Assert.Equal(section, ops.OfType<AddMemberOp>().Single(m => m.Funcao == "viga").Secao);
        Assert.Contains(warning, Assert.Single(warnings), StringComparison.Ordinal);
    }

    /// <summary>
    /// Viga contínua de 5 m entre pilares, com a viga transversal chegando a 1 m do pilar (sem pilar no encontro): o trecho de
    /// 1 m é dimensionado pelos 5 m (PreDesign.Beam, periférica que apoia viga), como o de 4 m. A torção das vigas de
    /// concreto vai com 15 % da rigidez (NBR 6118:2023, 14.6.7.2) e chega à barra.
    /// </summary>
    [Fact]
    public void Trecho_curto_da_viga_continua_vai_pelo_vao_ate_os_pilares()
    {
        IfcProposedColumn C(double x, double y) => new("Térreo", x, y, 0, 3);
        IfcProposedBeam B(double x1, double y1, double x2, double y2) => new("Térreo", x1, y1, x2, y2, 3, 0.2);
        var layout = new IfcStructureLayout([C(0, 0), C(5, 0), C(1, 3)], [B(0, 0, 1, 0), B(1, 0, 5, 0), B(1, 0, 1, 3)], [], []);
        var ops = IfcStructureProposal.Build(new ModelDocument(), layout, IfcStructureChoice.Concrete, preSize: true).Operations
            .OfType<AddMemberOp>().Where(m => m.Funcao == "viga").ToList();
        var along = ops.Where(m => m.Yi == 0 && m.Yf == 0).Select(m => m.Secao).Distinct().ToList();
        Assert.Equal(PreDesign.Beam(5, peripheral: true, carriesBeams: true, width: 0.2) is var (w, h) ? $"Ret {Math.Round(w * 100)}x{Math.Round(h * 100)}" : "", Assert.Single(along));
        Assert.All(ops, m => Assert.Equal(IfcStructureProposal.CompatibilityTorsion, m.Torcao));

        var d = new ModelDocument();
        var next = ops[0].ToEdit(d).Apply(d);
        Assert.Equal(0.15, Assert.Single(next.Members.Values).Modifiers!.Torsion, 9);
    }
}
