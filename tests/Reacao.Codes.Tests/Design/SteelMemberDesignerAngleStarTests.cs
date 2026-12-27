using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Duas cantoneiras em Z (estrela) e opostas pelos vértices na fachada (NBR 8800:2024, 5.3 e 5.3.6): seção de simetria
/// pontual, com o centro de cisalhamento no centro geométrico. I_1 e I_2 conferidos com a seção que o catálogo monta
/// (contorno das peças) e a compressão refeita à mão: N_e por flexão no eixo de menor inércia com o maior K·L, por torção
/// pura (C_w = 0) e χ de 5.3.3. Com momento, a barra volta não verificada.
/// </summary>
public class SteelMemberDesignerAngleStarTests
{
    private const double Fy = 345e3, E = 200e6, G = 77e6;

    private static readonly (ProfileCatalog Catalog, CatalogProfile Profile) L = ProfileCatalogs.All
        .SelectMany(c => c.Profiles.Select(p => (Catalog: c, Profile: p))).First(t => t.Profile.Designation == "L 50,80 x 4,76");

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static (MemberCheckResult Result, CompositeSection Built) Check(CompositeArrangement arrangement, CompositeConnection connection, CompositeData data, Dictionary<string, double> mm, params SectionForces[] stations)
    {
        var built = new CompositeSection(L.Profile, arrangement, connection, data);
        var section = built.ToCoreSection() with
        {
            Profile = new CatalogReference(L.Catalog.Name, L.Profile.Designation) { Arrangement = arrangement.ToString(), Connection = connection.ToString(), Data = mm },
        };
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), section, SteelGrades.A572Grade50.ToCoreMaterial()));
        return (Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations))), built);
    }

    private static readonly SectionForces[] Strut = [new(0, -30, 0, 0, 0, 0, 0), new(3, -30, 0, 0, 0, 0, 0)];

    [Theory]
    [InlineData(CompositeArrangement.DoubleStar)]
    [InlineData(CompositeArrangement.DoubleVertex)]
    public void Compressao_pelos_eixos_principais_e_torcao_pura(CompositeArrangement arrangement)
    {
        // Soldadas contínuas, folga de 8 mm: uma peça só (sem 5.3.6).
        var (r, built) = Check(arrangement, CompositeConnection.Welded, new CompositeData { Separation = 8 }, new() { ["Separation"] = 8 }, Strut);
        var p = L.Profile.Properties;
        var c = built.Properties;
        // A seção do catálogo dá I_1 e I_2 (círculo de Mohr com o I_xy das peças); a fachada tem de chegar no mesmo.
        Assert.Equal(2 * p.Area, c.Area, 9);
        var area = c.Area;
        var ne2 = Math.PI * Math.PI * E * c.I2 / 9;
        var nez = G * 2 * p.J / ((c.I1 + c.I2) / area);
        var ne = Math.Min(ne2, nez);
        var lambda0 = Math.Sqrt(area * Fy / ne);
        var chi = lambda0 <= 1.5 ? Math.Pow(0.658, lambda0 * lambda0) : 0.877 / (lambda0 * lambda0);
        var a = (AngleSection)L.Profile.Section;
        // Abas AL3 (b/t ≤ 0,45·√(E/f_y), 5.1.3.1 e Tabela F.1): L 50,80 x 4,76 tem b/t = 10,7 < 10,8, área efetiva = bruta.
        Assert.True(a.A / a.T <= 0.45 * Math.Sqrt(E / Fy));
        var compression = r.Checks.Single(x => x.Id == "nbr8800.compressao");
        Assert.Equal(30 / (chi * area * Fy / 1.10), compression.Utilization, 4);
        // Esbeltez (5.3.7.1) também pelo eixo principal de menor inércia, e não pelos eixos geométricos.
        Assert.Equal(3 / Math.Sqrt(c.I2 / area), r.Checks.Single(x => x.Id == "nbr8800.esbeltez").Trail.Value, 6);
    }

    [Fact]
    public void Com_presilhas_entra_a_barra_composta_e_com_momento_volta_nao_verificada()
    {
        var data = new CompositeData { Separation = 8, BattenWidth = 60, BattenHeight = 60, BattenThickness = 6, BattenSpacing = 500 };
        var mm = new Dictionary<string, double> { ["Separation"] = 8, ["BattenSpacing"] = 500, ["BattenHeight"] = 60, ["BattenThickness"] = 6, ["BattenWidth"] = 60 };
        var (r, _) = Check(CompositeArrangement.DoubleStar, CompositeConnection.BattenPlates, data, mm, Strut);
        // Espaçamento das presilhas: ℓ/r_min de uma cantoneira (5.3.6.1).
        var spacing = r.Checks.Single(x => x.Id == "nbr8800.composta.espacamento");
        Assert.Equal(0.5 / L.Profile.Properties.Rmin, spacing.Trail.Value, 9);
        Assert.Contains(r.Checks.Single(x => x.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item?.StartsWith("5.3.6", StringComparison.Ordinal) == true);

        var (bent, _) = Check(CompositeArrangement.DoubleStar, CompositeConnection.BattenPlates, data, mm, new(0, -30, 0, 0, 0, 0.5, 0), new(3, -30, 0, 0, 0, 0, 0));
        Assert.Equal(CheckStatus.NotChecked, bent.Status);
        Assert.Contains(bent.Notes, n => n.Id == "COMPOSTA_SO_AXIAL");
    }
}
