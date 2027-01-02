using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Viga rígida na alma do pilar pelas chapas de continuidade (Tamboli, Handbook of Structural Steel Connection Design and
/// Details, 2. ed., ligações de momento no eixo fraco): a força da mesa, M/(d − t_f), vai inteira para a chapa.
/// </summary>
public class WebContinuityTests
{
    private const double Fd = 250e3 / 1.10;

    /// <summary>Pilar CS 300 × 62 no nó 1, vigas VS 300 × 23 nas duas faces da alma (2 e 3, em y) e VS 300 × 23 nas mesas (4 e 5, em x).</summary>
    private static StructuralModel Cross(bool top)
    {
        var m = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var n = m.AddNode(1, 0, 0, 3);
        m.AddMember(new Member(1, m.AddNode(2, 0, 0, 0), n, Profile("CS 300 x 62"), steel));
        if (!top)
        {
            m.AddMember(new Member(6, n, m.AddNode(7, 0, 0, 6), Profile("CS 300 x 62"), steel));
        }

        foreach (var (id, x, y) in new[] { (2, 0, 6), (3, 0, -6), (4, 6, 0), (5, -6, 0) })
        {
            m.AddMember(new Member(id, n, m.AddNode(id + 1, x, y, 3), Profile("VS 300 x 23"), steel));
        }

        return m;
    }

    /// <summary>Momento e cortante iguais ao longo das vigas da alma (2 e 3) e das mesas (4 e 5).</summary>
    private sealed class Ends(double web, double flange, double shear) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var (m, v) = memberId switch { 2 or 3 => (web, shear), 4 or 5 => (flange, shear), _ => (0.0, 0.0) };
            return [new(0, 0, 0, v, 0, m, 0), new(memberId is 1 or 6 ? 3 : 6, 0, 0, v, 0, m, 0)];
        }
    }

    [Fact]
    public void Chapa_de_continuidade_comum_entra_uma_vez_no_quantitativo()
    {
        // As vigas 2 e 3 chegam às duas faces da alma na mesma altura: as quatro meias chapas são das duas ligações.
        var model = Cross(top: false);
        var pair = new[] { ClassicTemplates.WebContinuity(model, 1, 1, 1, 2), ClassicTemplates.WebContinuity(model, 2, 1, 1, 3) };
        ConnectionTakeoff Of(params SteelConnection[] list)
        {
            model.Connections = [.. list];
            return ConnectionQuantities.Of(model);
        }

        var (one, other, both) = (Of(pair[0]), Of(pair[1]), Of(pair));
        Assert.Empty(both.Skipped);
        double D(string n) => ConnectionChecks.Dimension(model.Members.First(m => m.Id == 1), n)!.Value;
        var stiffeners = pair[0].Operations.OfType<StiffenerOperation>().ToList();
        Assert.Equal(2, stiffeners.Count);
        Assert.Equal(one.Plates.Sum(p => p.Count) + other.Plates.Sum(p => p.Count) - 4, both.Plates.Sum(p => p.Count));
        var mass = stiffeners.Sum(x => ((D("bf") - D("tw")) * (D("d") - 2 * D("tf")) - 4 * x.Chamfer * x.Chamfer) * x.Thickness * 7850); // quatro cantos chanfrados, c²/2 cada, em cada lado
        Assert.InRange(one.Plates.Sum(p => p.Mass) + other.Plates.Sum(p => p.Mass) - both.Plates.Sum(p => p.Mass), 0.99 * mass, 1.01 * mass);
    }

    [Fact]
    public void Metodo_dos_componentes_leva_a_forca_minima()
    {
        // NBR 8800:2024, 6.1.5.2: 5 kN de cortante sem momento sobem a 45 kN, como nas cargas da malha.
        var model = Cross(top: false);
        var g = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 4, SupportFace.ColumnFlange);
        double U(double shear) => EndPlateMomentDesign.Governing(model, new Ends(0, 0, shear), g)!.All().Single(x => x.Id.EndsWith(".cortante", StringComparison.Ordinal)).Verdict!.Utilization;
        Assert.True(U(45) > 0);
        Assert.Equal(U(45), U(5), 9);
        Assert.Equal(2 * U(45), U(90), 9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cruzamento_rigido_dos_dois_eixos_monta_sem_interferencia_e_atende(bool top)
    {
        var model = Cross(top);
        var forces = new Ends(30, 30, 40);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), forces).Connections;
        Assert.Equal(new[] { 2, 3 }, made.OfType<GenericConnection>().Where(g => g.Template == nameof(ClassicTemplates.WebContinuity)).Select(g => g.SupportedMember).Order());
        Assert.Equal(4, made.Count);
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.True(r.Trail?.Verdict is { Ok: true },
            $"{r.Connection.Id} {r.Problem} {string.Join("; ", (r.Trail?.All() ?? []).Where(s => s.Verdict is { Ok: false }).Select(s => $"{s.Title} {s.Verdict!.Utilization:0.00}"))}"));
    }

    [Fact]
    public void A_mesma_chapa_soma_a_espessura_das_vigas_dos_dois_eixos()
    {
        var model = Cross(top: false);
        var c = ClassicTemplates.WebContinuity(model, 1, 1, 1, 2);
        model.Connections = [c];
        var step = Assert.Single(Assert.Single(ConnectionChecks.Run(model, new Ends(40, 30, 40))).Trail!.All(), s => s.Id == "ligacao.continuidade");
        // VS 300 × 23: d = 300, b_f = 120, t_f = 6,3 mm. CS 300 × 62: b_f = 300, t_w = 8 mm, e o recorte das chapas em cada lado.
        var plate = c.Operations.OfType<StiffenerOperation>().First();
        var own = 40 / (0.300 - 0.0063) / (0.120 * Fd);
        var others = 30 / (0.300 - 0.0063) / ((0.300 - 0.008 - 2 * plate.Chamfer) * Fd);
        Assert.Equal(own + others, step.Value, 6);
        Assert.Equal((own + others) / plate.Thickness, step.Verdict!.Utilization, 4);
    }

    [Fact]
    public void A_forca_das_mesas_chega_as_chapas_de_continuidade()
    {
        var model = Cross(top: false);
        var c = ClassicTemplates.WebContinuity(model, 1, 1, 1, 2);
        var plates = c.Operations.OfType<StiffenerOperation>().Select(s => s.Id).ToList();
        Assert.Equal(2, plates.Count);
        double[] Worst(double moment)
        {
            var r = ConnectionFem.Analyze(model, c, [new MemberLoad(2, Vector3.Zero, new Vector3(moment, 0, 0))], 0.05);
            return [.. plates.Select(p => ConnectionFem.Check(model, c, r).Where(x => x.Part == p).Max(x => x.Utilization))];
        }

        // Tensão média na chapa em frente à mesa: F/(b_f·t)/(f_y/γ_a1). A chapa é mais larga que a mesa e a alma leva parte do momento, então a malha fica perto dela, igual nas duas chapas.
        var mean = 20 / (0.300 - 0.0063) / (0.120 * c.Operations.OfType<StiffenerOperation>().First().Thickness) / Fd;
        var (one, two) = (Worst(20), Worst(40));
        Assert.All(one, u => Assert.InRange(u / mean, 0.5, 2));
        Assert.InRange(one[0] / one[1], 0.9, 1.1);
        Assert.InRange(two[0] / one[0], 1.9, 2.1);
    }

    [Fact]
    public void Chapa_engrossa_quando_as_vigas_das_mesas_pedem_mais()
    {
        double Thickness(double flange)
        {
            var made = ConnectionGenerator.GeneratePreferred(Cross(top: false), new ConnectionPreference(Rigid: true), new Ends(60, flange, 40)).Connections;
            return made.OfType<GenericConnection>().First(g => g.Template == nameof(ClassicTemplates.WebContinuity)).Operations.OfType<StiffenerOperation>().First().Thickness;
        }

        Assert.True(Thickness(60) > Thickness(5), $"{Thickness(60)} {Thickness(5)}");
    }

    [Fact]
    public void Viga_inclinada_ou_de_mesa_larga_nao_recebe_o_modelo()
    {
        var model = Cross(top: false);
        var steel = SteelGrades.MR250.ToCoreMaterial();
        model.AddMember(new Member(8, model.Nodes.First(n => n.Id == 1), model.AddNode(20, 0, 6, 4), model.Members.First(m => m.Id == 2).Section, steel));
        model.AddMember(new Member(9, model.Nodes.First(n => n.Id == 1), model.AddNode(21, 0, 5, 3), model.Members.First(m => m.Id == 1).Section, steel));
        Assert.Contains("inclinada", Assert.Throws<ArgumentException>(() => ClassicTemplates.WebContinuity(model, 1, 1, 1, 8)).Message);
        Assert.Contains("mais larga", Assert.Throws<ArgumentException>(() => ClassicTemplates.WebContinuity(model, 1, 1, 1, 9)).Message);
    }
}
