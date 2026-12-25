using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Flexão oblíqua com compressão na verificação por barra, conferida com exemplo publicado: PFEIL, W.; PFEIL, M.
/// Estruturas de aço: dimensionamento prático de acordo com a NBR 8800:2008. 8. ed. LTC, 2009, Problema 7.6.3, p. 221–222
/// (CVS 450 x 116 em MR250, 6 m, sem contenção lateral, N_d = 1120 kN, M_dx = 72,7 kN·m e M_dy = 31,2 kN·m já com B_1).
/// </summary>
public class PublishedCombinedTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Fact]
    public void Pfeil_7_6_3_coluna_com_flexao_obliqua()
    {
        var cvs = ProfileCatalogs.Nbr5884.TryFind("CVS 450 x 116", out var p) ? p : throw new InvalidOperationException();
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 6), cvs.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Column, LateralBuckling = new() { Cb = 1.0 } },
        });
        // Momentos constantes ao longo da coluna (os do meio do vão, já amplificados pelo B_1 do livro).
        SectionForces At(double x) => new(x, -1120, 0, 0, 0, 72.7, 31.2);
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([At(0), At(3), At(6)])));

        // Livro: N_d,res = 2309 kN (χ = 0,685 de tabela), M_dx,res = 540,6 kN·m (FLT, C_b = 1), M_dy,res = 164 kN·m.
        // Diferenças de até 2 % vêm do χ tabelado e dos arredondamentos do livro.
        Assert.Equal(1120 / 2309.0, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 0.02);
        Assert.Equal(72.7 / 540.6, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 0.005);
        Assert.Equal(31.2 / 164.0, r.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 0.005);
        // O livro soma 0,49 + 0,13 + 0,19 = 0,81 sem o 8/9 de 5.5.1.2-a); com ele, 0,49 + 8/9·(0,13 + 0,19) = 0,77.
        Assert.Equal(1120 / 2309.0 + 8.0 / 9 * (72.7 / 540.6 + 31.2 / 164.0), r.Checks.Single(c => c.Id == "nbr8800.interacao").Utilization, 0.02);
        // Pilar: a Tabela B.1 não dá flecha de pilar (o deslocamento lateral é do ColumnDrift), então sem a nota de flecha.
        Assert.DoesNotContain(r.Notes, n => n.Id == "FLECHA_NAO_VERIFICADA");
    }
}
