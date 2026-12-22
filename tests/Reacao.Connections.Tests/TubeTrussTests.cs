using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Treliça de tubo circular: diagonais soldadas direto no banzo (EN 1993-1-8, 7.4, a formulação da NBR 16239).</summary>
public class TubeTrussTests
{
    private static Section P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();

    /// <summary>
    /// Nó K com afastamento, conta fechada da tabela 7.2: banzo Ø 114,3 × 4,75, diagonais Ø 60,3 × 3,0 a 53,13° (tg θ = 4/3),
    /// MR250, banzo comprimido a 100 kN. g = (d₀/2)·sen(2θ)/sen²θ − d₁/sen θ; γ = 12,03; n_p = N/(A·f_y);
    /// N_Rd = k_g·k_p·f_y·t₀²/sen θ·(1,8 + 10,2·d₁/d₀)/1,10; punção f_y·t₀·π·d₁·(1 + sen θ)/(2·sen²θ)/(√3·1,10).
    /// </summary>
    [Fact]
    public void No_K_de_tubo_circular_segue_a_tabela_7_2()
    {
        var (d0, t0, d1, t1) = (0.1143, 0.00475, 0.0603, 0.003);
        var theta = Math.Atan2(4, 3);
        var (s, fy) = (0.8, 250e3);
        var area = Math.PI * (d0 * d0 - Math.Pow(d0 - 2 * t0, 2)) / 4;
        var gap = d0 / 2 * Math.Sin(2 * theta) / (s * s) - d1 / s;
        Assert.Equal(0.01035, gap, 5);
        var gamma = d0 / (2 * t0);
        var kg = Math.Pow(gamma, 0.2) * (1 + 0.024 * Math.Pow(gamma, 1.2) / (1 + Math.Exp(0.5 * gap / t0 - 1.33)));
        var np = 100 / area / fy;
        var kp = 1 - 0.3 * np * (1 + np);
        var face = kg * kp * fy * t0 * t0 / s * (1.8 + 10.2 * d1 / d0) / 1.10;
        var punch = fy * t0 * Math.PI * d1 * (1 + s) / (2 * s * s) / Math.Sqrt(3) / 1.10;

        var braces = new[] { new TubeBrace(1, d1, t1, theta, 60, 0, 0.004), new TubeBrace(2, d1, t1, theta, 0, 60, 0.004) };
        var trail = TubeJointDesign.Check(d0, t0, area, "MR250", 100, braces, "MR250").All().ToList();
        Assert.Equal(face, trail.First(x => x.Title == "Plastificação da face do banzo (barra 1)").Value, 6);
        Assert.Equal(punch, trail.First(x => x.Title == "Punção da parede do banzo (barra 2)").Value, 6);
        Assert.True(trail.Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
        Assert.Equal(60 / face, trail[0].Verdict!.Utilization, 9); // a face governa (≈ 81 kN contra 120 kN da punção)
    }

    /// <summary>Diagonais grossas demais para o banzo se sobrepõem (g &lt; t₁ + t₂): o nó sai reprovado pelo domínio, com o motivo.</summary>
    [Fact]
    public void Diagonais_sobrepostas_reprovam_pelo_dominio()
    {
        var theta = Math.Atan2(4, 3);
        var braces = new[] { new TubeBrace(1, 0.1016, 0.004, theta, 10, 0, 0.005), new TubeBrace(2, 0.1016, 0.004, theta, 0, 10, 0.005) };
        var trail = TubeJointDesign.Check(0.1143, 0.006, 0.002, "MR250", 0, braces, "MR250");
        var range = trail.All().Single(x => x.Title == "Domínio de validade do nó");
        Assert.False(range.Verdict!.Ok);
        Assert.Contains("sobrepõem", range.Comment);
        Assert.False(trail.Verdict!.Ok);
    }

    private sealed class Axial(Func<int, double> n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = (combination == "ELU1" ? 1 : -0.5) * n(memberId);
            return new[] { new SectionForces(0, f, 0, 0, 0, 0, 0), new SectionForces(1, f, 0, 0, 0, 0, 0) };
        }
    }

    /// <summary>
    /// Cobertura em tubos: tesoura Warren de 6 m com banzos Ø 114,3 × 4,75 e diagonais Ø 60,3 × 3,0 entre dois pilares
    /// 100 × 100 × 4,75, terças U enrijecido nos nós do banzo de cima. Toda ponta de barra que não continua ganha ligação:
    /// diagonais soldadas direto no banzo (nós K), banzos e a diagonal de ponta na cartela do pilar, terças na chapa de
    /// apoio sobre o tubo. Nada se cruza e as verificações passam.
    /// </summary>
    [Fact]
    public void Cobertura_em_tubos_sai_toda_ligada()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web, column, purlin) = (P("Tubo Ø 114,30 x 4,75"), P("Tubo Ø 60,30 x 3,00"), P("Tubo 100 x 100 x 4,75"), P("Ue 150 x 60 x 20 x 2,25"));
        var (id, nid) = (1, 1);
        Node N(double x, double y, double z) => model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-9) ?? model.AddNode(nid++, x, y, z);
        void Bar(double x0, double z0, double x1, double z1, Section s, MemberRole role, double y0 = 0, double y1 = 0) =>
            model.AddMember(new Member(id++, N(x0, y0, z0), N(x1, y1, z1), s, steel) { Design = new MemberDesign { Role = role } });
        var bottom = new[] { 0, 0.75, 2.25, 3.75, 5.25, 6 };
        for (var i = 0; i < 4; i++)
        {
            Bar(1.5 * i, 5, 1.5 * (i + 1), 5, chord, MemberRole.Beam);
        }

        for (var i = 0; i + 1 < bottom.Length; i++)
        {
            Bar(bottom[i], 4, bottom[i + 1], 4, chord, MemberRole.Beam);
        }

        for (var i = 1; i < bottom.Length - 1; i++)
        {
            Bar(bottom[i], 4, bottom[i] - 0.75, 5, web, MemberRole.Brace);
            Bar(bottom[i], 4, bottom[i] + 0.75, 5, web, MemberRole.Brace);
        }

        foreach (var x in new[] { 0.0, 6 })
        {
            Bar(x, 0, x, 4, column, MemberRole.Column);
            Bar(x, 4, x, 5, column, MemberRole.Column);
            model.AddSupport(Support.Pinned(N(x, 0, 0)));
        }

        foreach (var x in new[] { 1.5, 3, 4.5 })
        {
            Bar(x, 5, x, 5, purlin, MemberRole.Purlin, 0, 5);
        }

        var forces = new Axial(m => model.Members.First(x => x.Id == m).Design!.Role switch { MemberRole.Purlin => 2, MemberRole.Brace => 30, _ => 50 });
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces);
        model.Connections = made.Connections;
        var linked = made.Connections.SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        foreach (var m in model.Members.Where(m => m.Design?.Role != MemberRole.Column))
        {
            foreach (var end in new[] { m.Start, m.End }.Where(n => n.Z > 0.1 && !(m.Design?.Role == MemberRole.Purlin && n.Y > 1)))
            {
                var continues = model.Members.Any(o => o != m && o.Section.Name == m.Section.Name && (o.Start == end || o.End == end)
                    && Math.Abs(Math.Abs((o.End.X - o.Start.X) * (m.End.X - m.Start.X) + (o.End.Z - o.Start.Z) * (m.End.Z - m.Start.Z))
                        - o.Length * m.Length) < 1e-6);
                Assert.True(continues || linked.Contains((end.Id, m.Id)), $"barra {m.Id} sem ligação no nó {end.Id}");
            }
        }

        Assert.Equal(7, made.Connections.OfType<GenericConnection>().Count(c => c.Template == nameof(BracingTemplates.TubeJoint)));
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, $"ligação {r.Connection.Id}: {r.Problem} {r.Trail?.Verdict?.Utilization}"));
    }
}
