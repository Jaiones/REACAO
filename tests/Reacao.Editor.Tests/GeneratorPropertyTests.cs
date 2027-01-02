using Reacao.Catalogs;
using Reacao.Editor.Catalog;
using Reacao.Codes.Design;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpões e prédios gerados com medidas sorteadas (sementes fixas), vento da NBR 6123 pelo gerador: as reações equilibram
/// as cargas dos panos, nenhum pano fica sem carga ou com carga perdida, nenhuma barra sai da verificação sem aviso e, com a
/// planta simétrica, a barra e a sua espelhada têm o mesmo aproveitamento.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos (o CI usa o padrão).</remarks>
public sealed class GeneratorPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 3;

    private static Section S(string d) => ShedSweepTests.S(d);

    private static T Pick<T>(Random r, params T[] options) => options[r.Next(options.Length)];

    /// <summary>Módulos simétricos: a segunda metade repete a primeira.</summary>
    private static double[] Mirrored(Random r, int count, double min, double max)
    {
        var half = Enumerable.Range(0, (count + 1) / 2).Select(_ => Math.Round(min + (max - min) * r.NextDouble(), 1)).ToArray();
        return [.. half, .. half.Take(count / 2).Reverse()];
    }

    internal static (ModelDocument Doc, double X, double Y, bool Sides, string Text) Shed(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b, int digits = 1) => Math.Round(a + (b - a) * r.NextDouble(), digits);
        var span = U(8, 20);
        var naves = Pick(r, 1, 1, 2, 3);
        var bays = Mirrored(r, r.Next(1, 5), 4, 7);
        while (Math.Max(bays.Sum(), span * naves) > 4 * Math.Min(bays.Sum(), span * naves))
            bays = [.. bays, .. bays]; // a Tabela 4 da NBR 6123 vai até a/b = 4
        var eave = U(3.5, 8);
        var ridge = Math.Round(eave + span / 2 * U(0.06, 0.35, 2), 2);
        var (purlins, girts, sag) = (r.Next(2, 7), r.Next(0, 5), r.Next(0, 3));
        var (gable, simple, sheeting, support) = (r.Next(4) > 0, r.Next(2) == 0, r.Next(2) == 0, Pick(r, SupportType.Fixed, SupportType.Pinned));
        var light = S(Pick(r, "Ue 150 x 60 x 20 x 2,00", "Ue 200 x 75 x 20 x 2,00"));
        var doc = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, bays, eave, ridge, purlins, S(Pick(r, "W 310 x 38,7", "W 200 x 35,9")), S("W 310 x 32,7"),
            light, S("Redondo 15,88"), Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial(), support, loadPanels: true,
            sagRods: sag, sagRod: S("Redondo 12,70"), girtSpaces: girts, girt: light, gableEnds: gable, gablePost: S("W 200 x 15,0"),
            simplySupportedPurlins: simple, naves: naves, steelSheeting: sheeting).Apply(ModelDocument.Empty());
        // Com longarina no oitão a planta não é simétrica: ela é fixa no pilar da esquerda e chega ao da direita em furo oblongo.
        // Com duas ou três naves também não: a terça da calha fica deitada numa das duas águas.
        return (doc, span * naves, bays.Sum(), naves == 1 && !(gable && girts > 1), $"galpão {naves}×{span} m, módulos {string.Join("+", bays)}, {eave}/{ridge} m, terças {purlins}, longarinas {girts}, correntes {sag}, oitão {gable}, biapoiadas {simple}, telha {sheeting}, {support}");
    }

    internal static (ModelDocument Doc, double X, double Y, bool Sides, string Text) Building(int seed)
    {
        var r = new Random(seed);
        var (xs, ys) = (Mirrored(r, r.Next(1, 4), 6, 8), Mirrored(r, r.Next(1, 4), 6, 8)); // a/b até 4
        var hs = Enumerable.Range(0, r.Next(1, 4)).Select(_ => Math.Round(2.8 + r.NextDouble(), 1)).ToArray();
        var secondaries = r.Next(0, 4);
        // Vão do meio, ou os dois da ponta: a planta contraventada continua simétrica.
        int[] Braced(int n) => n % 2 == 1 ? [n / 2] : [0, n - 1];
        var doc = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), xs, ys, hs, S("W 250 x 73,0"), S("W 410 x 38,8"), S("W 310 x 32,7"), S("Redondo 25,40"),
            Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial(), Pick(r, SupportType.Fixed, SupportType.Pinned), secondaries, Braced(xs.Length), Braced(ys.Length)).Apply(ModelDocument.Empty());
        return (doc, xs.Sum(), ys.Sum(), true, $"prédio {string.Join("+", xs)} × {string.Join("+", ys)}, {string.Join("+", hs)} m, {secondaries} secundárias");
    }

    /// <summary>Galpão com tesoura treliçada de tubo no lugar da viga: duas águas ou uma, uma a três naves, oitão de pilaretes ou não.</summary>
    internal static (ModelDocument Doc, double X, double Y, bool Sides, string Text) RoofTruss(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b, int digits = 1) => Math.Round(a + (b - a) * r.NextDouble(), digits);
        var (span, mono, eave) = (U(10, 24), r.Next(4) == 0, U(4, 8));
        var naves = mono ? 1 : Pick(r, 1, 1, 2, 3);
        var bays = Mirrored(r, r.Next(2, 5), 4, 7);
        while (Math.Max(bays.Sum(), span * naves) > 4 * Math.Min(bays.Sum(), span * naves))
            bays = [.. bays, .. bays];
        var ridge = Math.Round(eave + (mono ? span : span / 2) * U(mono ? 0.1 : 0.06, 0.25, 2), 2); // uma água abaixo de 5° não tem coeficiente na NBR 6123
        var (purlins, girts, gable, depth) = (r.Next(2, 7), r.Next(0, 4), r.Next(2) == 0, U(0.6, 1.5));
        var pattern = Pick(r, TrussPattern.Pratt, TrussPattern.Howe, TrussPattern.Warren);
        var (light, steel, post) = (S("Ue 200 x 75 x 20 x 2,00"), Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial(), S("W 200 x 15,0"));
        var shed = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, bays, eave, ridge, purlins, S("W 310 x 38,7"), S("W 310 x 32,7"), light, S("Redondo 15,88"), steel,
            Pick(r, SupportType.Fixed, SupportType.Pinned), loadPanels: true, girtSpaces: girts, girt: light, gableEnds: gable, gablePost: post, naves: naves, monoSlope: mono);
        var doc = GeneratorEdits.TrussRafters(shed, new Vec3(0, 0, 0), span, bays, eave, depth, pattern, S("Tubo 100 x 100 x 6,35"), S("Tubo 60 x 60 x 3,00"), steel, naves, post)
            .Apply(ModelDocument.Empty());
        // Painéis de sentido alternado na Warren, longarina do oitão fixa num lado só e a terça da calha entre naves, deitada
        // numa das águas: a planta não é simétrica.
        return (doc, span * naves, bays.Sum(), !mono && naves == 1 && pattern != TrussPattern.Warren && !(gable && girts > 1),
            $"tesoura {pattern} {naves}×{span} m, módulos {string.Join("+", bays)}, {eave}/{ridge} m, altura {depth}, terças {purlins}, longarinas {girts}, oitão {gable}, uma água {mono}");
    }

    // O X de parede (e da fila do meio) chega a um nó do pilar 5 cm acima da base: no nível da placa não cabem a arruela e a
    // porca do tirante (relato da frente Ligações, 27/12).
    [Fact]
    public void X_de_parede_chega_acima_da_placa_de_base()
    {
        foreach (var make in new Func<int, (ModelDocument Doc, double X, double Y, bool Sides, string Text)>[] { Shed, RoofTruss })
            for (var seed = First; seed < First + Seeds; seed++)
            {
                var (doc, _, _, _, text) = make(seed);
                var walls = doc.Members.Values.Where(m => m.Design?.Role == MemberRole.Tie && Math.Abs(m.Start.X - m.End.X) < 1e-6
                    && Math.Min(m.Start.Z, m.End.Z) < 1).ToList();
                Assert.True(walls.Count > 0, text);
                foreach (var m in walls)
                {
                    var foot = m.Start.Z < m.End.Z ? m.Start : m.End;
                    Assert.True(Math.Abs(foot.Z - GeneratorEdits.BraceFoot) < 1e-9, $"{text}: X {m.Id} com pé em z = {foot.Z}");
                    Assert.True(doc.Members.Values.Count(c => c.Design?.Role == MemberRole.Column && (c.Start.Id == foot.Id || c.End.Id == foot.Id)) == 2,
                        $"{text}: pé do X {m.Id} fora de um nó do pilar");
                }

                // Nenhum X de plano vertical (parede ou fila do meio) cruza pilar, viga ou escora sem nó: na fila do meio o X da
                // altura toda cruzava a escora a meia altura.
                static Vec3 P(Node n) => new(n.X, n.Y, n.Z);
                foreach (var x in doc.Members.Values.Where(m => m.Design?.Role == MemberRole.Tie && Math.Abs(m.Start.X - m.End.X) < 1e-6))
                    foreach (var o in doc.Members.Values.Where(o => o.Design?.Role is MemberRole.Column or MemberRole.Beam or MemberRole.Brace))
                        Assert.True(DrawEdits.Crossing(P(x.Start), P(x.End), P(o.Start), P(o.End)) is null, $"{text}: X {x.Id} cruza a barra {o.Id} sem nó");
            }
    }

    // Diagonal vertical entre tesouras: com o módulo de mais de 3 vezes a altura dela, desce dos dois nós de cima ao meio da escora de baixo,
    // que passa contínua por ele e flamba de lado no módulo inteiro. Nenhuma fica quase paralela à escora no mesmo nó.
    [Fact]
    public void Diagonal_entre_tesouras_nao_fica_deitada_sobre_a_escora()
    {
        var middles = 0;
        for (var seed = First; seed < First + Seeds; seed++)
        {
            var (doc, _, _, _, text) = RoofTruss(seed);
            var along = doc.Members.Values.Where(m => m.Design?.Role == MemberRole.Brace && Math.Abs(m.Start.X - m.End.X) < 1e-6 && Math.Abs(m.Start.Y - m.End.Y) > 1e-3).ToList();
            foreach (var m in along.Where(m => Math.Abs(m.Start.Z - m.End.Z) > 1e-3))
            {
                var low = m.Start.Z < m.End.Z ? m.Start : m.End;
                var (run, rise) = (Math.Abs(m.Start.Y - m.End.Y), Math.Abs(m.Start.Z - m.End.Z));
                var halves = along.Where(o => Math.Abs(o.Start.Z - o.End.Z) < 1e-6 && (o.Start.Id == low.Id || o.End.Id == low.Id)
                    && doc.Members.Values.All(c => c.Design?.Role != MemberRole.Beam || c.Start.Id != low.Id && c.End.Id != low.Id)).ToList();
                if (halves.Count == 0)
                    continue;
                middles++;
                Assert.Equal(2, halves.Count);
                Assert.True(2 * run > 3 * rise, text);
                Assert.All(halves, h => Assert.Equal(2 * h.Length, (CriterionEdits.Effective(doc, h).BucklingY?.Length ?? CriterionEdits.Effective(doc, h).BucklingZ?.Length)!.Value, 6));
            }
        }

        Assert.True(middles > 0);
    }

    // O banzo inferior da tesoura só é preso fora do plano nos nós com escora e nos pilares (nós alternados): o comprimento de
    // flambagem fora do plano gravado vai de uma contenção à outra (NBR 8800:2008, Anexo E, E.2, K = 1 entre pontos contidos).
    // Antes valia o comprimento do painel, metade do real, contra a segurança na sucção do vento.
    [Fact]
    public void Banzo_inferior_flamba_fora_do_plano_entre_escoras()
    {
        for (var seed = First; seed < First + Seeds; seed++)
        {
            var (doc, _, _, _, text) = RoofTruss(seed);
            var chord = S("Tubo 100 x 100 x 6,35");
            // O banzo de cima tem terça nos nós; o de baixo, não.
            var purlinNodes = doc.Members.Values.Where(m => m.Section == S("Ue 200 x 75 x 20 x 2,00")).SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
            var bottom = doc.Members.Values.Where(m => m.Section == chord && m.Design?.Role == MemberRole.Beam
                && !purlinNodes.Contains(m.Start.Id) && !purlinNodes.Contains(m.End.Id)).ToList();
            Assert.True(bottom.Count > 0, text);
            // Contido fora do plano: nó com barra ao longo de Y (escora, diagonal da ponta) ou no pilar.
            var held = doc.Members.Values.Where(m => Math.Abs(m.Start.Y - m.End.Y) > 1e-3 || m.Section == S("W 310 x 38,7"))
                .SelectMany(m => new[] { m.Start, m.End }).Select(P).ToHashSet();
            static (long, long, long) P(Node n) => ((long)Math.Round(n.X * 1e3), (long)Math.Round(n.Y * 1e3), (long)Math.Round(n.Z * 1e3));
            var model = ModelBridge.ToModel(doc);
            foreach (var m in bottom)
            {
                var row = bottom.Where(o => Math.Abs(o.Start.Y - m.Start.Y) < 1e-6).ToList();
                var stops = row.SelectMany(o => new[] { o.Start, o.End }).Where(n => held.Contains(P(n))).Select(n => n.X).ToList();
                var (x0, x1) = (Math.Min(m.Start.X, m.End.X), Math.Max(m.Start.X, m.End.X));
                var expected = (stops.Where(x => x >= x1 - 1e-6).Min() - stops.Where(x => x <= x0 + 1e-6).Max()) * m.Length / (x1 - x0);
                var e = model.GetMember(m.Id).LocalAxes();
                var axis = Math.Abs(e[1, 1]) >= Math.Abs(e[2, 1]) ? CriterionEdits.Effective(doc, m).BucklingZ : CriterionEdits.Effective(doc, m).BucklingY;
                Assert.True(Math.Abs((axis?.Length ?? m.Length) - expected) < 1e-3, $"{text}: banzo {m.Id} com {axis?.Length ?? m.Length:0.###} m fora do plano, contenções a {expected:0.###} m");
            }

            // Aviso ao abrir: a tesoura gravada antes (sem o comprimento fora do plano) é marcada; a de agora não.
            var stale = MemberDesignEdits.Set(bottom.ToDictionary(m => m.Id, m => (CriterionEdits.Effective(doc, m) with { BucklingY = null, BucklingZ = null }, m.Placement ?? new SectionPlacement()))).Apply(doc);
            var fix = Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Name == "1858");
            Assert.False(fix.Applies(model), text);
            // Com escora em todos os nós (banzo esbelto) não há nó solto, e nada a avisar.
            var loose = bottom.Any(m => CriterionEdits.Effective(doc, m) is { } x && (x.BucklingY?.Length ?? x.BucklingZ?.Length) is not null);
            Assert.Equal(loose, fix.Applies(ModelBridge.ToModel(stale)));
        }
    }

    [Fact]
    public void Galpao_sorteado() => Each(Shed);

    [Fact]
    public void Tesoura_trelicada_sorteada() => Each(RoofTruss);

    [Fact]
    public void Predio_sorteado() => Each(Building);

    private void Each(Func<int, (ModelDocument Doc, double X, double Y, bool Sides, string Text)> make)
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var text = "";
            try
            {
                var m = make(seed);
                text = m.Text;
                foreach (var e in Problems(m.Doc, m.X, m.Y, m.Sides).Take(6))
                    failures.Add($"semente {seed} ({text}): {e}");
            }
            catch (Exception e)
            {
                failures.Add($"semente {seed} ({text}): {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}");
            }
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }

    private static IEnumerable<string> Problems(ModelDocument doc, double width, double length, bool sides)
    {
        // Cargas: peso próprio e telha ou laje (G), sobrecarga (Q) e o vento gerado nas quatro direções.
        var model = ModelBridge.ToModel(doc);
        var g = new LoadCase("G", true) { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        foreach (var p in model.LoadPanels.Where(p => Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.05))
        {
            g.Add(new PanelLoad(p.Id, -0.2));
            q.Add(new PanelLoad(p.Id, -0.5));
        }

        model.AddLoadCase(g);
        model.AddLoadCase(q);
        model.Wind = new WindSettings { V0 = 38, Cpi = [-0.3, 0.2], Panels = WindEdits.EnvelopePanels(doc) };
        var wind = WindCaseGenerator.Generate(model);
        foreach (var c in wind.Cases)
            model.AddLoadCase(c.Case);
        foreach (var p in model.Wind.Panels ?? [])
            if (!wind.Cases.Any(c => c.Case.PanelLoads.Any(l => l.Panel == p && l.Value != 0)))
                yield return $"pano {p} sem vento em nenhum caso";
        model.AddCombination(new LoadCombination("ELU G + Q", [new(g, 1.25), new(q, 1.5)]));
        foreach (var c in wind.Cases)
            model.AddCombination(new LoadCombination("ELU G + " + c.Case.Name, [new(g, 1), new(c.Case, 1.4)]));

        doc = ModelBridge.FromModel(model);
        var set = AnalysisRunner.Run(doc, 1, secondOrder: false); // a geometria sorteada com perfil fixo; a 2ª ordem pede o perfil dimensionado
        foreach (var m in set.Messages.Where(m => m.Severity == MessageSeverity.Error || m.Code is "CARGA_FORA_DO_CALCULO" or "PANO_FORA_DO_PLANO" or "PANO_SEM_VENTO" || m.Text.Contains("NO_SOBRE_BARRA")))
            yield return $"{m.Code}: {m.Text}";
        if (set.Messages.Any(m => m.Severity == MessageSeverity.Error))
            yield break;

        // Equilíbrio, com a resultante dos panos somada aqui: valor × área × normal (ou direção global).
        foreach (var c in model.LoadCases)
        {
            var sum = Vector3.Zero;
            foreach (var l in c.PanelLoads)
            {
                var outline = model.FindLoadPanel(l.Panel)!.Outline;
                var axis = l.Direction switch { LoadDirection.GlobalX => new(1, 0, 0), LoadDirection.GlobalY => new(0, 1, 0), LoadDirection.GlobalZ => new Vector3(0, 0, 1), _ => PlaneGeometry.Normal(outline) };
                sum += axis * (l.Value * PlaneGeometry.Area(outline));
            }

            if (c.IncludeSelfWeight)
                sum += new Vector3(0, 0, -model.Members.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length));
            if (c.PanelLoads.Count == 0 || c.UniformLoads.Count + c.DistributedLoads.Count + c.NodalLoads.Count + c.PointLoads.Count > 0)
                continue; // o atrito do vento vai nas barras: fora da soma dos panos
            var state = set.States.Single(s => s.Name == c.Name).State!;
            var reactions = model.Supports.Select(s => state.Reaction(s.Node.Id)).Aggregate(Vector3.Zero, (a, x) => a + new Vector3(x.Fx, x.Fy, x.Fz));
            var scale = model.Supports.Sum(s => { var x = state.Reaction(s.Node.Id); return Math.Abs(x.Fx) + Math.Abs(x.Fy) + Math.Abs(x.Fz); });
            if ((sum + reactions).Length > 1e-4 * (1 + scale))
                yield return $"{c.Name}: cargas {sum} e reações {reactions}";
        }

        var forces = new ResultDesignForces(set);
        var checks = GroupOptimizer.Steel(model).Check(model, forces, model.Members.Select(m => m.Id).ToList()).ToDictionary(c => c.MemberId);
        foreach (var m in model.Members)
        {
            if (!checks.TryGetValue(m.Id, out var c) || c.Checks.Count == 0 && c.Notes.Count == 0)
                yield return $"barra {m.Id} ({m.Design?.Role}) fora da verificação sem aviso";
        }

        double MinN(int id) => forces.Combinations.Where(c => c.Ultimate).Min(c => forces.Stations(id, c.Name).Min(f => f.N));

        // Espelhos da planta nos dois eixos.
        static bool Same(Vector3 a, Node b) => (a - new Vector3(b.X, b.Y, b.Z)).Length < 1e-4;
        foreach (var (name, sx, sy) in new[] { ("esquerda e direita", true, false), ("frente e fundo", false, true) }.Where(a => a.Item3 || sides))
        {
            var worst = new List<(double Gap, bool First, string Text)>();
            foreach (var m in model.Members)
            {
                Vector3 M(Node p) => new(sx ? width - p.X : p.X, sy ? length - p.Y : p.Y, p.Z);
                var (start, end) = (M(m.Start), M(m.End));
                var other = model.Members.FirstOrDefault(o => Same(start, o.Start) && Same(end, o.End) || Same(start, o.End) && Same(end, o.Start));
                if (other is null)
                {
                    worst.Add((99, true, $"{name}: a barra {m.Id} ({m.Design?.Role}) não tem espelhada"));
                    continue;
                }

                var (a, b) = (checks[m.Id], checks[other.Id]);
                var gap = Math.Abs(a.Utilization - b.Utilization) / Math.Max(0.1, Math.Max(a.Utilization, b.Utilization));
                if (gap > 0.01 || a.Status != b.Status)
                    worst.Add((gap, m.Id < other.Id, $"{name}: barras {m.Id} e {other.Id} ({m.Design?.Role}, {m.Section.Name}, z {m.Start.Z:0.##}–{m.End.Z:0.##}): {a.Utilization:0.000} {a.Checks.MaxBy(x => x.Utilization)?.Id} {a.Status} e {b.Utilization:0.000} {b.Checks.MaxBy(x => x.Utilization)?.Id} {b.Status} N mínimo {MinN(m.Id):g3} e {MinN(other.Id):g3}"));
            }

            foreach (var w in worst.Where(w => w.First).OrderByDescending(w => w.Gap).Take(3))
                yield return $"{w.Text} [{worst.Count(x => x.First)} pares]";
        }
    }
}
