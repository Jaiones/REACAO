using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio de um pavimento de concreto de ponta a ponta: laje 4 × 4 m (h = 10 cm) sobre quatro vigas 15 × 40 nos eixos,
/// quatro pilares 20 × 20 de 3 m e sapatas. Confere que o cálculo, as verificações e o detalhamento conversam:
/// equilíbrio (a soma das reações é a carga, ¼ em cada pilar por simetria), momento da laje entre a placa
/// engastada e a apoiada (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959, Tabelas 8 e 35:
/// 0,0231·q·a² e (0,0368 + ν·0,0368)·q·a² no centro da placa quadrada), pilares e vigas verificados e detalhados, e a
/// sapata verificada com as reações das combinações.
/// </summary>
public sealed class ConcreteBuildingTests
{
    private const double A = 4, H = 3, Q = 5, Gamma = 1.4;

    private static StructuralModel Building(string? fireMinutes = null)
    {
        var m = new StructuralModel();
        CriterionLink? Link(MemberRole role)
        {
            if (fireMinutes is null)
                return null;
            var name = $"Concreto {role}";
            m.SetDesignCriterion(new DesignCriterion(name, MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = role })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = fireMinutes } });
            return new CriterionLink(name);
        }

        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var corners = new[] { (0.0, 0.0), (A, 0.0), (A, A), (0.0, A) };
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = corners[i];
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, x, y, 0)));
            m.AddNode(i + 5, x, y, H);
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode(i + 5), new RectangleSection(0.20, 0.20).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Column }, Criterion = Link(MemberRole.Column) });
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 5, m.GetNode(i + 5), m.GetNode((i + 1) % 4 + 5), new RectangleSection(0.15, 0.40).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Beam }, Criterion = Link(MemberRole.Beam) });

        m.SetPlate(new Plate(1, [.. corners.Select(p => new Vector3(p.Item1, p.Item2, H))], 0.10, c30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, Gamma));
        m.Foundations = [.. Enumerable.Range(1, 4).Select(i =>
            new Foundation(i, FoundationKind.Footing, [new FoundationColumn(i, 0.20, 0.20)], 1.0, 1.0, 0.40, 0.04, 25_000) { SoilPressure = 300 })];
        return m;
    }

    [Fact]
    public void One_storey_building_closes_from_slab_to_footing()
    {
        var document = ModelBridge.FromModel(Building());
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var model = ModelBridge.ToModel(document);
        var state = set.States.Single(s => s.Name == "ELU").State!;

        // Equilíbrio: a carga da laje desce inteira, ¼ em cada pilar.
        var load = Gamma * Q * A * A;
        var reactions = Enumerable.Range(1, 4).Select(n => state.Reaction(n).Fz).ToList();
        Assert.Equal(load, reactions.Sum(), 6);
        Assert.All(reactions, r => Assert.Equal(load / 4, r, 3));

        // Laje sobre vigas flexíveis: momento no centro entre a engastada e a simplesmente apoiada (ν = 0,2).
        var slab = Assert.Single(SlabChecks.Flexure(model, set));
        Assert.True(slab.Ok, slab.Error);
        var qa2 = Gamma * Q * A * A;
        Assert.InRange(slab.MdBottomX, 0.0231 * qa2, 1.05 * 0.0368 * 1.2 * qa2);
        Assert.InRange(slab.MdBottomX / slab.MdBottomY, 0.95, 1.05); // simetria

        // Vigas e pilares verificados e detalhados.
        var forces = new ResultDesignForces(set);
        var checks = new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(8, checks.Count);
        Assert.All(checks, c => Assert.True(c.Status == Reacao.Codes.Design.CheckStatus.Ok, $"barra {c.MemberId}: {c.Status} {string.Join("; ", c.Notes.Select(n => n.Message))}"));
        Assert.All(Enumerable.Range(1, 4), id => Assert.NotNull(ConcreteMemberDesigner.ColumnRebars(model, id, forces)));
        Assert.All(Enumerable.Range(5, 4), id => Assert.NotNull(ConcreteMemberDesigner.BeamRebars(model, id, forces)));
        Assert.NotNull(ConcreteMemberDesigner.SlabRebars(model, 1, (slab.AsBottomX, slab.AsBottomY, slab.AsTopX, slab.AsTopY), SlabChecks.Moments(model, set)));

        // Sapatas pelas reações: verificadas, todas iguais por simetria.
        var report = AssistantReports.Foundations(document, "teste");
        Assert.Equal(4, report.Fundacoes.Count);
        Assert.All(report.Fundacoes, r => Assert.NotEmpty(r.Verificacoes!));
        Assert.All(report.Fundacoes, r => Assert.All(r.Verificacoes!, v => Assert.True(v.Atende, $"sapata {r.Fundacao}: {v.Verificacao} {v.Aproveitamento}")));

        // Sapata baixa demais para as barras do pilar: a nota traz a altura, e com ela a nota some.
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(4, 0.010) }];
        string[] Notes(double h)
        {
            model.Foundations = [.. model.Foundations.Select(f => f with { H = h })];
            return [.. FoundationChecks.WithStarters(model, model.Foundations[0], new(1, null, [], []), forces).Notes.Where(n => n.Id == "ANCORAGEM_ESPERAS").Select(n => n.Message)];
        }

        var wanted = System.Text.RegularExpressions.Regex.Match(Assert.Single(Notes(0.10)), @"Use h = (\d+) cm").Groups[1].Value;
        Assert.Empty(Notes(int.Parse(wanted, System.Globalization.CultureInfo.InvariantCulture) / 100.0));
        Assert.Single(Notes(int.Parse(wanted, System.Globalization.CultureInfo.InvariantCulture) / 100.0 - 0.05));

        // Com as barras automáticas, que mudam com a altura, a pedida é a menor em que as que saem nela ancoram: toda altura abaixo dela reprova.
        model.Reinforcements = [];
        StructuralModel At(double h) => model.WithFoundations([.. model.Foundations.Select(f => f with { H = h })]);
        bool Anchors(double h) => ConcreteMemberDesigner.DetailColumn(At(h), 1, forces)!.Checks.Single(c => c.Id == "ANCORAGEM_FUNDACAO").Ok;
        var footing = model.Foundations.Single(f => f.Columns[0].Node == model.GetMember(1).Start.Id) with { H = 0.10 };
        var lowest = ConcreteMemberDesigner.HeightToAnchor(footing, ConcreteMemberDesigner.StarterHeight(At(0.10), footing, forces));
        Assert.InRange(lowest, 0.15, 0.80);
        Assert.True(Anchors(lowest));
        for (var h = 0.10; h < lowest - 0.01; h += 0.05)
            Assert.False(Anchors(h), $"{h:0.00} < {lowest:0.00}");
    }

    [Fact]
    public void Fire_time_in_the_criterion_checks_beams_columns_and_the_slab_by_its_supports()
    {
        // NBR 15200:2024, 8.2: laje quadrada sobre quatro vigas, h = 10 cm atende até 90 min (h mínimo 100) e não a 120 (120).
        StructuralModel With(string minutes, Action<StructuralModel>? change = null)
        {
            var m = Building(minutes);
            change?.Invoke(m);
            return m;
        }

        SlabFireRow Slab(StructuralModel m, ResultSet set) => SlabChecks.Fire(m, SlabChecks.Flexure(m, set), SlabChecks.Ribbed(m, set)).First(r => r.Plate == 1);
        var m90 = With("90");
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m90), 1, TestContext.Current.CancellationToken);
        var row = Slab(m90, set);
        Assert.True(row.Ok, row.Error);
        Assert.Equal(("duas direções, ly/lx 1,00", 0.100, 0.015), (row.Kind, row.HeightNeeded, row.C1Needed));
        Assert.False(Slab(With("120"), set).Ok);
        Assert.Empty(SlabChecks.Fire(Building(), [], []));

        // Sem o dado, o memorial diz o que não foi verificado; com ele, a edição da norma.
        var (off, none) = Reacao.Editor.Reports.DesignCoverage.ConcreteOptional(Building());
        Assert.Contains(off, t => t.StartsWith("9 ") && t.Contains("incêndio não verificada"));
        Assert.Contains(off, t => t.StartsWith("1 ") && t.Contains("vibração do piso não verificada"));
        Assert.Null(none);
        var (on, edition) = Reacao.Editor.Reports.DesignCoverage.ConcreteOptional(m90);
        Assert.Contains("vibração", Assert.Single(on));
        Assert.Contains("15200:2024", edition);
        Assert.All(on, t => Assert.Contains(t, Reacao.Editor.Reports.DesignCoverage.Outside(m90, slabsChecked: true)));

        // Laje vizinha pela borda: contínua, mas em 90 min só com a negativa até 0,3·ℓ mais ℓb (8.2.3); com 0,25·ℓ ela conta como apoiada. Sem uma das vigas: bordas sem apoio, tabela de uma direção (30 mm em 90 min).
        var c30 = m90.Plates.Single().Material;
        void Neighbour(StructuralModel m) => m.SetPlate(new Plate(2, [new(A, 0, H), new(2 * A, 0, H), new(2 * A, A, H), new(A, A, H)], 0.10, c30, 0.5));
        Assert.Equal("contínua", Slab(With("60", Neighbour), set).Kind);
        Assert.Equal("duas direções, ly/lx 1,00", Slab(With("90", Neighbour), set).Kind);
        Assert.Equal(0.030, Slab(With("90", m => m.RemoveMember(5)), set).C1Needed);

        // As barras: todo pilar e toda viga com a verificação ou com a pendência, nunca em silêncio.
        var checks = new ConcreteMemberDesigner().Check(m90, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);
        Assert.All(checks, c => Assert.True(c.Checks.Any(k => k.Id == "INCENDIO") || c.Notes.Any(n => n.Id == Reacao.Codes.Design.PendingChecks.Fire)));
    }

    [Fact]
    public void Floor_frequency_takes_the_beams_and_not_the_columns_or_the_sway()
    {
        // NBR 6118:2023, 23.3. Laje de 4 × 4 × 0,10 sobre vigas flexíveis: abaixo da apoiada em bordas rígidas,
        // f = (π/a²)·√(D/m) (Timoshenko, Vibration Problems in Engineering), e acima da estimativa de Dunkerley com a viga sozinha.
        double Frequency(double beamDepth)
        {
            var m = Building();
            m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FloorFrequency] = "4" } });
            foreach (var b in m.Members.Where(x => x.Design!.Role == MemberRole.Beam).ToList())
                m.ReplaceMember(b.With(section: new RectangleSection(0.15, beamDepth).ToCoreSection()));
            var q = m.LoadCases.Single();
            m.AddCombination(new LoadCombination("QP", [(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
            m.AddCombination(new LoadCombination("FR", [(q, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
            var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
            var row = Assert.Single(SlabChecks.Vibration(m, SlabChecks.Serviceability(m, set), SlabChecks.Ribbed(m, set), set, TestContext.Current.CancellationToken));
            Assert.Null(row.Error);
            return row.Frequency;
        }

        var ecs = Building().Plates.Single().Material.ElasticModulus;
        var (mass, stiffness) = (Q / 9.80665, ecs * 0.10 * 0.10 * 0.10 / 12 / (1 - 0.04));
        var rigid = Math.PI / (A * A) * Math.Sqrt(stiffness / mass);
        // Viga biapoiada com o quinhão triangular da laje: q = 5·a/4 por metro em média.
        double Beam(double h) => Math.PI / (2 * A * A) * Math.Sqrt(ecs * 0.15 * h * h * h / 12 / (mass * A / 4));
        var (shallow, deep) = (Frequency(0.30), Frequency(0.60));
        Assert.True(shallow < deep, $"{shallow} {deep}");
        Assert.InRange(shallow, 0.9 / Math.Sqrt(1 / (rigid * rigid) + 1 / (Beam(0.30) * Beam(0.30))), rigid);
        Assert.InRange(deep, 0.85 * rigid, 1.35 * rigid); // a torção das vigas engasta um pouco a borda
    }
}
