using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fachada do concreto (ABNT NBR 6118:2023) conferida contra as funções de base já testadas em conta fechada: a fachada
/// só precisa levar os esforços e as dimensões certas até elas.
/// </summary>
public class ConcreteMemberDesignerTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Model(double b, double h, MemberRole role, double length = 5, string material = "C30")
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, role == MemberRole.Column ? 0 : length, 0, role == MemberRole.Column ? length : 0);
        var mat = material == "S" ? SteelGrades.A572Grade50.ToCoreMaterial() : Reacao.Catalogs.Materials.Concrete.FromFck(double.Parse(material[1..])).ToCoreMaterial();
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(b, h).ToCoreSection(), mat)
        {
            Design = new MemberDesign { Role = role },
        });
        return m;
    }

    [Fact]
    public void Furo_na_alma_da_viga_pela_13_2_5_1()
    {
        // Viga 20 × 50 de 5 m, cobrimento 3 cm (distância mínima à face: máx(5 cm; 2·3 cm) = 6 cm), momento positivo no vão.
        var forces = new Forces([new(0, 0, 0, 100, 0, -60, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -100, 0, -60, 0)]);
        MemberCheckResult Run(params MemberWebOpening[] holes)
        {
            var model = new StructuralModel();
            model.AddNode(1, 0, 0, 0);
            model.AddNode(2, 5, 0, 0);
            model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam }, WebOpenings = holes });
            return new ConcreteMemberDesigner().Check(model, forces).Single();
        }

        // Ø10 cm no meio do vão, 10 cm abaixo do eixo (zona tracionada), a 2,45 m do apoio (≥ 2h): dispensado (a, b, c),
        // e a borda fica a 0,25 − 0,10 − 0,05 = 10 cm da face de baixo: aproveitamento 6/10.
        var ok = Run(new MemberWebOpening(2.5, -0.10, 0.10, 0.10, WebOpeningShape.Circle));
        Assert.Equal(0.6, ok.Checks.Single(k => k.Id == "FURO.nbr6118").Utilization, 9);
        Assert.DoesNotContain(ok.Notes, n => n.Id is "FURO_SECAO_REMANESCENTE" or PendingChecks.WebOpeningsNote);
        // 17 cm abaixo do eixo: borda a 3 cm da face, abaixo dos 6 cm, reprova (6/3 = 2).
        Assert.Equal(2, Run(new MemberWebOpening(2.5, -0.17, 0.10, 0.10, WebOpeningShape.Circle)).Checks.Single(k => k.Id == "FURO.nbr6118").Utilization, 9);
        // Zona tracionada (a): o furo inteiro abaixo de x = 0,45·d da face de cima (14.6.4.3), d = 0,50 − 0,03 − 0,015 =
        // 0,455 m e 0,45·d = 0,20475 m. Ø8 cm no eixo: borda de cima a 0,25 − 0,04 = 0,21 m, dispensado.
        var axis = Run(new MemberWebOpening(2.5, 0, 0.08, 0.08, WebOpeningShape.Circle));
        Assert.DoesNotContain(axis.Notes, n => n.Id is "FURO_SECAO_REMANESCENTE" or PendingChecks.WebOpeningsNote);
        // Ø15 cm no eixo: maior que 12 cm (b) e com a borda a 0,175 m da face de cima (a): distância à face conferida (6/17,5)
        // e banzos de 17,5 cm verificados, com z = 0,15 + 0,175 = 0,325 m e N = 120/0,325 = 369 kN; as barras saem no detalhamento.
        var big = Run(new MemberWebOpening(2.5, 0, 0.15, 0.15, WebOpeningShape.Circle));
        Assert.Equal(0.06 / 0.175, big.Checks.Single(k => k.Id == "FURO.nbr6118").Utilization, 9);
        var chords = big.Checks.Single(k => k.Id == "FURO_BANZOS.nbr6118");
        double Value(MemberCheck k, string symbol) => k.Trail.Symbols.Single(y => y.Name == symbol).Value;
        Assert.Equal(120 / 0.325, Value(chords, "Ninf"), 6);
        Assert.Equal(-120 / 0.325, Value(chords, "Nsup"), 6);
        Assert.True(PendingChecks.IsPending(Assert.Single(big.Notes, n => n.Id == "FURO_FLECHA")));
        Assert.DoesNotContain(big.Notes, n => n.Id is "FURO_SECAO_REMANESCENTE" or PendingChecks.WebOpeningsNote);

        // Fora do alcance da conta (perto do apoio, banzo esbelto, outro furo ao lado): segue como não verificada.
        void Unchecked(string why, params MemberWebOpening[] holes)
        {
            var note = Assert.Single(Run(holes).Notes, n => n.Id == "FURO_SECAO_REMANESCENTE");
            Assert.Contains(why, note.Message);
            Assert.True(PendingChecks.IsPending(note));
        }

        Unchecked("nó da ponta", new MemberWebOpening(0.6, 0, 0.30, 0.20, WebOpeningShape.Rectangle));
        Unchecked("outro furo", new MemberWebOpening(2.2, 0, 0.30, 0.20, WebOpeningShape.Rectangle), new MemberWebOpening(2.8, 0, 0.30, 0.20, WebOpeningShape.Rectangle));
        Unchecked("esbelto", new MemberWebOpening(2.5, 0, 1.60, 0.20, WebOpeningShape.Rectangle));

        // A mesma abertura com V = 50 kN no meio: banzo comprimido com a cortante toda, V·a/2 nas pontas e 2·V de estribos ao lado.
        var sheared = Run(new MemberWebOpening(1.25, 0, 0.30, 0.20, WebOpeningShape.Rectangle)).Checks.Single(k => k.Id == "FURO_BANZOS.nbr6118");
        Assert.Equal(56, Value(sheared, "Vd"), 6); // 100·(1 − 1,10/2,5)
        Assert.Equal(2 * 56 / 43.478, Value(sheared, "As,susp"), 3);
    }

    [Fact]
    public void Abertura_grande_sai_com_as_barras()
    {
        // Viga 20 × 50 de 5 m com 20 kN/m e abertura de 30 × 20 cm no eixo, a 1,75 m do apoio: banzos de 15 cm.
        const double q = 20, l = 5;
        var forces = new Forces([.. Enumerable.Range(0, 51).Select(i => i * l / 50).Select(x => new SectionForces(x, 0, 0, q * (l / 2 - x), 0, q * x * (l - x) / 2, 0))]);
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam }, WebOpenings = [new(1.75, 0, 0.30, 0.20, WebOpeningShape.Rectangle)] });
        var r = new ConcreteMemberDesigner().Check(model, forces).Single();
        double Value(string symbol) => r.Checks.Single(k => k.Id == "FURO_BANZOS.nbr6118").Trail.Symbols.Single(y => y.Name == symbol).Value;
        Assert.True(PendingChecks.IsPending(Assert.Single(r.Notes, n => n.Id == "FURO_FLECHA")));
        Assert.DoesNotContain(r.Notes, n => n.Id == "FURO_ARMADURA");

        // As barras no meio da abertura cobrem cada face dos banzos, e os estribos, o banzo e a suspensão de cada lado.
        var bars = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!.Bars;
        double Steel(double from, double to) => bars.Where(x => x.Kind == RebarKind.Longitudinal && x.Points.Zip(x.Points.Skip(1)).Any(p => Math.Abs(p.First.Z - p.Second.Z) < 1e-6
                && Math.Min(p.First.X, p.Second.X) < 1.60 && Math.Max(p.First.X, p.Second.X) > 1.90 && p.First.Z > from && p.First.Z < to)).Sum(x => Math.PI * x.Diameter * x.Diameter / 4) * 1e4;
        Assert.InRange(Steel(.175, .25) / Value("As,sup"), 1, 2.5);
        Assert.InRange(Steel(.10, .175) / Value("As,sup"), 1, 2.5);
        Assert.InRange(Steel(-.25, -.175) / Value("As,inf"), 1, 2.5);
        Assert.InRange(Steel(-.175, -.10) / Value("As,inf"), 1, 2.5);
        var hoops = bars.Where(x => x.Kind == RebarKind.Stirrup).ToList();
        double Tall(RebarPlacement x) => x.Points.Max(p => p.Z) - x.Points.Min(p => p.Z);
        double Hoops(double from, double to, bool full) => hoops.Where(x => Tall(x) > .40 == full).Sum(x => Enumerable.Range(0, x.Count).Count(i => x.Points[0].X + i * x.Spacing is var at && at > from && at < to))
            * 2 * Math.PI * hoops[0].Diameter * hoops[0].Diameter / 4 * 1e4;
        Assert.InRange(Hoops(1.60 - .5 / 3 - 1e-6, 1.60, true) / Value("As,susp"), 1, 3);
        Assert.InRange(Hoops(1.90, 1.90 + .5 / 3 + 1e-6, true) / Value("As,susp"), 1, 3);
        Assert.True(Hoops(1.60, 1.90, false) >= .30 * (Value("Asw,sup/s") + Value("Asw,inf/s")));
        // Nada atravessa o vazio.
        Assert.DoesNotContain(bars, x => x.Points.Append(x.Points[0]).Zip(x.Points.Skip(1)).Any(p => Enumerable.Range(0, 41).Select(i => p.First + (p.Second - p.First) * (i / 40.0))
            .Any(q => q.X > 1.60 && q.X < 1.90 && q.Z > -.10 && q.Z < .10)));
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(model, forces));
        Assert.Empty(ConcreteMemberDesigner.BarClashes(model, forces));
        Assert.Contains(bars, x => x.Points.Count > 2 && x.Points.Zip(x.Points.Skip(1)).Any(p => Math.Abs(p.First.Z - p.Second.Z) > .05 && Math.Abs(p.First.X - p.Second.X) > .05)); // inclinadas

        // Armadura gravada sem os banzos: o detalhamento cobra.
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new(2, 0.010), Top = new(2, 0.005) }];
        Assert.True(new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization > 1);
    }

    [Fact]
    public void Armadura_de_pele_para_no_cobrimento_da_abertura()
    {
        // Viga 20 × 80 de 6 m, com pele, e abertura de 40 × 35 cm: as laterais da altura dela saem em dois pedaços.
        const double q = 30, l = 6;
        var forces = new Forces([.. Enumerable.Range(0, 61).Select(i => i * l / 60).Select(x => new SectionForces(x, 0, 0, q * (l / 2 - x), 0, q * x * (l - x) / 2, 0))]);
        StructuralModel Beam(params MemberWebOpening[] holes)
        {
            var model = new StructuralModel();
            model.AddNode(1, 0, 0, 0);
            model.AddNode(2, l, 0, 0);
            model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new RectangleSection(0.20, 0.80).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam }, WebOpenings = holes });
            return model;
        }

        var bars = ConcreteMemberDesigner.BeamRebars(Beam(new MemberWebOpening(3, 0, 0.40, 0.35, WebOpeningShape.Rectangle)), 1, forces)!.Bars;
        bool Side(RebarPlacement x) => x.Kind == RebarKind.Longitudinal && x.Points.Count == 2 && Math.Abs(x.Points[0].Z) < 0.175;
        var plain = ConcreteMemberDesigner.BeamRebars(Beam(), 1, forces)!.Bars.Where(Side).ToList();
        Assert.NotEmpty(plain);
        Assert.Equal(2 * plain.Count, bars.Count(Side));
        Assert.All(bars.Where(Side), x => Assert.True(x.Points.Max(p => p.X) <= 2.80 - 0.029 || x.Points.Min(p => p.X) >= 3.20 + 0.029));
    }

    [Fact]
    public void Viga_baixa_demais_reprova_so_ela()
    {
        // Viga de 5 cm (caso de IFC pré-dimensionado): d' ≥ d com cobrimento 2,5 cm + 1,5 cm até o eixo; a verificação
        // não pode derrubar o modelo inteiro, só reprovar esta barra.
        var forces = new Forces([new(0, 0, 0, 10, 0, -5, 0), new(1, 0, 0, -10, 0, -5, 0)]);
        var r = new ConcreteMemberDesigner().Check(Model(0.20, 0.05, MemberRole.Beam, 1), forces).Single();
        Assert.Contains(r.Notes, i => i.Id == "SECAO_BAIXA" && i.Kind == CriteriaIssueKind.Error);
    }

    [Theory]
    [InlineData(5.0, true)]
    [InlineData(25.0, false)]
    public void Viga_com_momento_no_plano_fraco_e_verificada_a_flexao_obliqua(double mz, bool passes)
    {
        // NBR 6118:2023, 17.2.5 e 17.2.2. Viga 20 × 50, C30, só Mz, com 2 φ 10 gravadas em cada face (0,785 cm² por barra, todas nos
        // cantos); d no plano fraco = 0,20 − 0,03 − 0,005 − 0,005 = 0,16 m. Limites com o bloco retangular (Carvalho e Figueiredo
        // Filho, Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado, 4. ed., 2014, cap. 3): por baixo, só as duas
        // barras do lado tracionado, MRd ≥ 2·34,1·(0,16 − 0,4·0,009) = 10,7 kN·m; por cima, as quatro no braço máximo,
        // MRd ≤ 4·34,1·0,16 = 21,8 kN·m. 5 kN·m atende; 25 kN·m não.
        var forces = new Forces([new(0, 0, 0, 0, 0, 0, mz), new(1, 0, 0, 0, 0, 0, mz)]);
        var model = Model(0.20, 0.50, MemberRole.Beam, 1);
        var bars = new BarSet(2, 0.010);
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = bars, Top = bars }];
        var r = new ConcreteMemberDesigner().Check(model, forces).Single();
        Assert.DoesNotContain(r.Notes, i => i.Id == "FLEXAO_OBLIQUA_VIGA");
        var oblique = r.Checks.Single(k => k.Id == "FLEXAO_OBLIQUA_VIGA");
        Assert.Equal(passes, oblique.Utilization <= 1);
        Assert.InRange(oblique.Utilization, mz / 21.8, mz / 10.7);

        // Sem barras gravadas, as automáticas sobem até passar, e o detalhamento leva as mesmas. Antes a verificação ficava com a
        // armadura calculada só para o My, e trocar a bitola não mudava o resultado.
        model.Reinforcements = [];
        var auto = new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single(k => k.Id == "FLEXAO_OBLIQUA_VIGA");
        Assert.True(auto.Utilization <= 1);
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        Assert.Equal((detail.Bottom.Area + (detail.Top?.Area ?? 0)) * 1e4, auto.Trail.Symbols.Where(x => x.Name is "As,inf" or "As,sup").Sum(x => x.Value), 9);
    }

    [Fact]
    public void Viga_estreita_ou_sem_travamento_lateral_fica_com_pendencia()
    {
        // NBR 6118:2023, 13.2.2 (bw ≥ 12 cm) e 15.10 (b ≥ ℓ0/50 e b ≥ βfl·h, βfl = 0,40 retangular, Tabela 15.1).
        var forces = new Forces([new(0, 0, 0, 10, 0, -5, 0), new(1, 0, 0, -10, 0, -5, 0)]);
        Assert.Contains(new ConcreteMemberDesigner().Check(Model(0.10, 0.30, MemberRole.Beam, 1), forces).Single().Notes, i => i.Id == "VIGA_ESTREITA" && PendingChecks.IsPending(i));
        // 15 × 60 sem laje: 0,4·0,60 = 24 cm > 15 cm.
        var slender = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.15, 0.60, MemberRole.Beam, 1), forces).Single().Notes, i => i.Id == "INSTABILIDADE_LATERAL");
        Assert.True(PendingChecks.IsPending(slender));
        Assert.Contains("24 cm", slender.Message);
        // 25 × 60 com vão de 1 m: 25 ≥ 24 e 25 ≥ 100/50, sem pendência.
        Assert.DoesNotContain(new ConcreteMemberDesigner().Check(Model(0.25, 0.60, MemberRole.Beam, 1), forces).Single().Notes, i => i.Id is "INSTABILIDADE_LATERAL" or "VIGA_ESTREITA");
    }

    [Fact]
    public void Viga_que_nem_com_armadura_dupla_fecha_reprova_so_ela()
    {
        // Viga 12 × 14 com 50 kN·m (caso de IFC pré-dimensionado): pede armadura dupla, mas d' passa da linha neutra limite
        // x = 0,45·d (14.6.4.3) e a armadura de compressão não trabalha. Sai SECAO_INSUFICIENTE, sem exceção.
        var forces = new Forces([new(0, 0, 0, 30, 0, -50, 0), new(1, 0, 0, -30, 0, -50, 0)]);
        var r = new ConcreteMemberDesigner().Check(Model(0.12, 0.14, MemberRole.Beam, 1), forces).Single();
        Assert.Contains(r.Notes, i => i.Id == "SECAO_INSUFICIENTE" && i.Kind == CriteriaIssueKind.Error);
        Assert.Equal(CheckStatus.NotChecked, r.Status);
    }

    [Fact]
    public void Viga_sob_laje_de_malha_grossa_fica_com_pendencia()
    {
        // Viga de 6 m na borda de uma laje: com malha grossa a viga fica com esforço a menos (prédio de 16 pavimentos da
        // UFRJ, frente de memoriais). A laje em esquadro sai em quadriláteros refinados junto aos pilares e não precisa de
        // aviso (Reacao.Solver.Tests.SlabBeamShearMeshTests); a de lado torto sai em triângulos com nós a mais junto aos
        // pilares, com pendência acima de 0,5 m (em esquadro, acima de 1 m, pelo momento no apoio 7% abaixo com 2 m); as cascas lançadas à mão não refinam: pendência acima de 0,25 m.
        var forces = new Forces([new(0, 0, 0, 100, 0, -60, 0), new(3, 0, 0, 0, 0, 60, 0), new(6, 0, 0, -100, 0, -60, 0)]);
        bool Pending(StructuralModel model) => new ConcreteMemberDesigner().Check(model, forces).Single().Notes.Any(n => n.Id == "MALHA_LAJE_GROSSA" && PendingChecks.IsPending(n));
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        Assert.False(Pending(Model(0.20, 0.50, MemberRole.Beam, 6)));
        foreach (var (mesh, skewed, expected) in new[] { (1.0, false, false), (2.0, false, true), (1.0, true, true), (0.5, true, false), (0.25, true, false) })
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, 6);
            model.SetPlate(new Plate(1, [new(0, 0, 0), new(6, 0, 0), new(skewed ? 7 : 6, 4, 0), new(0, 4, 0)], 0.12, concrete, mesh));
            Assert.Equal(expected, Pending(model));
        }

        foreach (var (size, expected) in new[] { (1.0, true), (0.25, false) })
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, 6);
            var n = (int)Math.Round(6 / size);
            var row = Enumerable.Range(0, n + 1).Select(i => i == 0 ? model.GetNode(1) : i == n ? model.GetNode(2) : model.AddNode(10 + i, i * size, 0, 0)).ToArray();
            var back = Enumerable.Range(0, n + 1).Select(i => model.AddNode(100 + i, i * size, size, 0)).ToArray();
            for (var i = 0; i < n; i++)
                model.AddShell(new ShellElement(i + 1, row[i], row[i + 1], back[i + 1], back[i], 0.12, concrete));
            Assert.Equal(expected, Pending(model));
        }
    }

    [Fact]
    public void Viga_paralela_a_vigota_biapoiada_avisa_a_faixa_de_laje_que_falta()
    {
        // Carvalho e Figueiredo Filho, Cálculo e detalhamento de estruturas usuais de concreto armado, 3. ed., cap. 2: as duas vigas
        // paralelas às vigotas levam (42 − 17λ) % da carga, λ = largura/vão até 2. Laje de 6 (vão) × 6 m: 25 %, 12,5 % por viga = 0,75 m
        // de faixa; 6 × 12 m: 8 %, 0,48 m; com laje dos dois lados as faixas somam.
        var forces = new Forces([new(0, 0, 0, 30, 0, 0, 0), new(3, 0, 0, 0, 0, 45, 0), new(6, 0, 0, -30, 0, 0, 0)]);
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial();
        Plate Slab(int id, double width, Vector3 direction, bool pinned) => new(id, [new(0, 0, 0), new(6, 0, 0), new(6, width, 0), new(0, width, 0)], 0.16, concrete, 0.25)
        {
            System = new SlabSystem(SlabType.Lattice) { Product = "TR 12645", PinnedRibs = pinned, Direction = direction, RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.16, Topping = 0.04 },
        };
        string? Note(params Plate[] plates)
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, 6);
            foreach (var p in plates) model.SetPlate(p);
            return new ConcreteMemberDesigner().Check(model, forces).Single().Notes.SingleOrDefault(n => n.Id == "VIGA_PARALELA_VIGOTA" && PendingChecks.IsPending(n))?.Message;
        }

        var (along, across) = (new Vector3(1, 0, 0), new Vector3(0, 1, 0));
        Assert.Contains("0,75 m", Note(Slab(1, 6, along, true)));
        Assert.Contains("0,48 m", Note(Slab(1, 12, along, true)));
        Assert.Contains("1,23 m", Note(Slab(1, 6, along, true), Slab(2, -12, along, true)));
        Assert.Null(Note(Slab(1, 6, across, true))); // apoia as vigotas: já recebe a carga toda
        Assert.Null(Note(Slab(1, 6, along, false))); // capa contínua: a parte dela está no cálculo
        Assert.Null(Note());
    }

    [Fact]
    public void BeamMatchesFlexureAndShear()
    {
        // Viga 20 × 50, C30, CAA II: cobrimento 3 cm (Tabela 7.2) + 1,5 cm → d = 0,455 m.
        var forces = new Forces([new(0, 0, 0, 150, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -150, 0, 0, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), forces));
        var c = new ConcreteDesignParameters(30);
        var flex = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 120, c);
        var flexure = r.Checks.Single(k => k.Id == "FLEXAO");
        Assert.Equal((flex.As + flex.AsCompression) / (0.04 * 0.1), flexure.Utilization, 9);
        Assert.Equal(2.5, flexure.X);
        var shear = r.Checks.Single(k => k.Id == "CORTANTE");
        Assert.Equal(150 / BeamShear.ModelI(0.20, 0.455, 150, c).VRd2, shear.Utilization, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Contains("As", flexure.Trail.ToText());
    }

    [Fact]
    public void SavedReinforcementBelowTheRequiredFails()
    {
        // A viga do teste acima com a armadura editada (formato 26): 2 φ10 embaixo contra a As de 120 kN·m falha; 4 φ16
        // (8,04 cm²) atende. Antes, as verificações só comparavam a necessária com a máxima e a barra saía "atende".
        var forces = new Forces([new(0, 0, 0, 150, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -150, 0, 0, 0)]);
        var model = Model(0.20, 0.50, MemberRole.Beam);
        var need = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 120, new ConcreteDesignParameters(30)).As;
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(2, 0.010) }];
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, forces));
        Assert.Equal(need / (2 * Math.PI * 0.01 * 0.01 / 4), r.Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, r.Status);
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(4, 0.016) }];
        Assert.Equal(CheckStatus.Ok, Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Status);
        model.Reinforcements = [];
        Assert.DoesNotContain(Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Checks, k => k.Id == "ARMADURA_ADOTADA");
    }

    [Fact]
    public void Armadura_editada_confere_as_duas_faces_e_o_estribo_com_torcao()
    {
        // Viga 20 × 50 com 120 kN·m no vão e −100 kN·m no apoio: 4 φ16 embaixo atendem e 2 φ10 em cima não. Antes só a face
        // da flexão que governa (a de baixo) era comparada, e a viga saía "atende".
        SectionForces[] stations = [new(0, 0, 0, 100, 0, -100, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -100, 0, 0, 0)];
        var model = Model(0.20, 0.50, MemberRole.Beam);
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(4, 0.016), Top = new BarSet(2, 0.010) }];
        var need = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 100, new ConcreteDesignParameters(30)).As;
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces(stations)));
        Assert.Equal(need / (2 * Math.PI * 0.01 * 0.01 / 4), r.Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, r.Status);

        // Estribo φ6,3 c/ 15 de dois ramos: chega para a cortante e não para ela com 12 kN·m de torção.
        model.Reinforcements = [new MemberReinforcement(1) { Stirrups = new StirrupSet(0.0063, 0.15) }];
        double Hoops(double t) => Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces(stations.Select(f => f with { T = t }).ToArray())))
            .Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization;
        Assert.True(Hoops(0) < 1);
        var c = new ConcreteDesignParameters(30);
        var hooped = ConcreteMemberDesigner.DetailBeam(model, 1, new Forces(stations.Select(f => f with { T = 12 }).ToArray()), stirrups: new(0.0063, 0.15))!;
        var branch = BeamShear.ModelI(0.20, 0.455, 100, c).Required / 2 + BeamTorsion.Design(0.20, 0.50, hooped.TorsionCorner!.Value, 12, c).A90PerS;
        Assert.Equal(branch / (Math.PI * 0.0063 * 0.0063 / 4 / 0.15), Hoops(12), 9);
        Assert.True(Hoops(12) > 1);

        // Longitudinal de torção (17.7.1.2): Asl repartida pelo perímetro ue soma-se à da flexão na face. Quatro barras com 4 %
        // a mais que a flexão de 120 kN·m pede atendem sem torção e não com 25 kN·m.
        var flexure = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 120, c).As;
        var phi = Math.Sqrt(1.04 * flexure / Math.PI);
        var bars = 4 * Math.PI * phi * phi / 4;
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(4, phi), Top = new BarSet(4, phi) }];
        double Longitudinal(double tsd) => Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces(stations.Select(f => f with { T = tsd }).ToArray())))
            .Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization;
        Assert.Equal(1 / 1.04, Longitudinal(0), 6);
        var barred = ConcreteMemberDesigner.DetailBeam(model, 1, new Forces(stations.Select(f => f with { T = 25 }).ToArray()), new(4, phi), new(4, phi))!;
        var t = BeamTorsion.Design(0.20, 0.50, barred.Cover + barred.Stirrups.Diameter + phi / 2, 25, c);
        var face = t.Asl * (0.20 - (0.20 + 0.50 - t.Ue / 2) / 2) / t.Ue;
        Assert.Equal((flexure + face) / bars, Longitudinal(25), 6);
        Assert.True(Longitudinal(25) > 1);
    }

    [Fact]
    public void Torcao_soma_com_a_cortante_da_pior_ponta()
    {
        // Torção constante e cortante maior na ponta final: V/VRd2 + T/TRd2 vale lá, qualquer que seja o sentido da barra.
        SectionForces[] stations = [new(0, 0, 0, 40, 10, 0, 0), new(5, 0, 0, -160, 10, 0, 0)];
        var c = new ConcreteDesignParameters(30);
        var c1 = ConcreteMemberDesigner.DetailBeam(Model(0.20, 0.50, MemberRole.Beam), 1, new Forces(stations))!.TorsionCorner!.Value;
        var u = 160 / BeamShear.ModelI(0.20, 0.455, 160, c).VRd2 + 10 / BeamTorsion.Design(0.20, 0.50, c1, 10, c).TRd2;
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), new Forces(stations)));
        Assert.Equal(u, r.Checks.Single(k => k.Id == "TORCAO").Utilization, 9);
    }

    [Fact]
    public void TeeBeamUsesTheFlangeForPositiveMomentAndTheWebForNegative()
    {
        // T 20x60 mesa 80x12 do catálogo, C30: M+ = 200 kN·m com a mesa comprimida, M− = −150 kN·m no retângulo 20 × 60.
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("T 20x60 mesa 80x12", out var tee));
        var model = Model(0.20, 0.60, MemberRole.Beam);
        var old = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, old.Start, old.End, tee!.ToCoreSection(), old.Material) { Design = old.Design });
        var c = new ConcreteDesignParameters(30);
        double U(BeamFlexureResult f) => (f.As + f.AsCompression) / (0.04 * (0.20 * 0.60 + 0.60 * 0.12));
        var positive = U(TeeBeamFlexure.Design(0.80, 0.12, 0.20, 0.60, 0.555, 0.045, 200, c));
        var negative = U(RectangularBeamFlexure.Design(0.20, 0.60, 0.555, 0.045, 150, c));

        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 0, 0, 100, 0, -150, 0), new(2.5, 0, 0, 0, 0, 200, 0)])));
        Assert.Equal(Math.Max(positive, negative), r.Checks.Single(k => k.Id == "FLEXAO").Utilization, 9);
        var onlyPositive = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(2.5, 0, 0, 0, 0, 200, 0)])));
        Assert.Equal(positive, onlyPositive.Checks.Single(k => k.Id == "FLEXAO").Utilization, 9);
        Assert.Equal(0.80, onlyPositive.Checks.Single(k => k.Id == "FLEXAO").Trail.Symbols.Single(x => x.Name == "bf").Value, 9);
        // Pouco momento negativo: a mínima é a da T com a mesa tracionada (17.3.5.2.1), não a da alma.
        var light = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 0, 0, 10, 0, -10, 0)])));
        Assert.Equal(TeeBeamFlexure.DesignFlangeInTension(0.80, 0.12, 0.20, 0.60, 0.555, 0.045, 10, c).AsMin * 1e4,
            light.Checks.Single(k => k.Id == "FLEXAO").Trail.Symbols.Single(x => x.Name == "As,mín").Value, 9);
    }

    [Fact]
    public void BeamWithTensionAddsNOverFydAndSmallEccentricityTensionsBothFaces()
    {
        // Viga 20 × 40, C30, d = h − borda: flexo-tração de grande excentricidade (17.2.2), Ms = Md − N·(d − h/2) e
        // As = As(Ms) + N/fyd; com M/N < d − h/2, as duas faces tracionadas pelo equilíbrio em torno de cada armadura.
        var model = Model(0.20, 0.40, MemberRole.Beam);
        var c = new ConcreteDesignParameters(30);
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var d = 0.40 - edge;
        var ys = d - 0.20;
        var fyd = 500_000 / 1.15;
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 30, 0, 10, 0, 30, 0)])));
        var k = r.Checks.Single(x => x.Id == "FLEXAO");
        Assert.Equal("Flexo-tração", k.Title);
        var expected = RectangularBeamFlexure.Design(0.2, 0.4, d, edge, 30 - 30 * ys, c).As + 30 / fyd;
        Assert.Equal(expected / (0.04 * 0.08), k.Utilization, 9);

        var small = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 300, 0, 0, 0, 10, 0)]))).Checks.Single(x => x.Id == "FLEXAO");
        var near = 300 * (0.20 - edge + 10 / 300.0) / ((d - edge) * fyd);
        var far = 300 * (ys - 10 / 300.0) / ((d - edge) * fyd);
        Assert.Equal((Math.Max(near, RectangularBeamFlexure.Design(0.2, 0.4, d, edge, 0, c).AsMin) + far) / (0.04 * 0.08), small.Utilization, 9);
        Assert.Equal(near + far, 300 / fyd, 9); // as duas faces somam N/fyd
    }

    [Fact]
    public void BeamWithCompressionOrMinorAxisMomentIsNotChecked()
    {
        // Barra não marcada como pilar com Nd = −300 kN (> 10 % de fcd·Ac = 0,1·30000/1,4·0,08 = 171 kN): sem flexo-compressão,
        // não verificada. Momento no plano de menor inércia: verificado pela flexão oblíqua (17.2.5), com a armadura de cada
        // face do My; com Mz = 6 kN·m sobre a de 30 kN·m, a de baixo (cerca de 2 cm²) não basta.
        var model = Model(0.20, 0.40, MemberRole.Beam);
        var pressed = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, -300, 0, 10, 0, 30, 0)])));
        Assert.Equal(CheckStatus.NotChecked, pressed.Status);
        Assert.Contains(pressed.Notes, n => n.Id == "NORMAL_NA_VIGA" && n.Kind == CriteriaIssueKind.Error);
        var oblique = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 0, 2, 10, 0, 30, 6)])));
        Assert.Equal(CheckStatus.Fails, oblique.Status);
        Assert.Equal("FLEXAO_OBLIQUA_VIGA", oblique.Checks.MaxBy(k => k.Utilization)!.Id);
        Assert.Equal(CheckStatus.Ok, Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, -100, 0, 10, 0, 30, 0)]))).Status);
    }

    [Fact]
    public void DeepBeamIsNotCheckedAsASlenderBeam()
    {
        // R. B. G. da Silva, "Vigas-parede: uma abordagem sobre métodos de análise e critérios de definição", trabalho de
        // especialização, UFMG, 2024 (repositorio.ufmg.br), itens 6.1 e 6.2: viga de 2 m, b = 30 cm, C30. Com h = 2 m e
        // qd = 1000 kN/m (Md = 500 kN·m) as bielas e tirantes pedem 11,52 cm² (16,59 com γn = 1,44); a viga esbelta, só a
        // mínima de 9 cm². Abaixo de ℓ/h = 2 (22.4) a biapoiada vai para bielas e tirantes; com h = 0,80 (ℓ/h = 2,5) segue viga.
        StructuralModel Simple(double h, double length = 2, bool end = true)
        {
            var m = Model(0.30, h, MemberRole.Beam, length);
            m.AddSupport(Support.Pinned(m.GetNode(1)));
            if (end)
                m.AddSupport(Support.Pinned(m.GetNode(2)));
            return m;
        }

        MemberCheckResult Check(StructuralModel m) => new ConcreteMemberDesigner().Check(m, new Forces([new(1, 0, 0, 500, 0, 500, 0)])).First(r => r.MemberId == 1);
        // Biapoiada abaixo de ℓ/h = 2: bielas e tirantes no lugar da flexão de viga esbelta. R = qd·ℓ/2 = 1000 kN e a = ℓ/4:
        // a biela fica no limite tg θ = 2 (22.3.1), z = 2a = 1 m e FSd = 500 kN, As = 500/(50/1,15) = 11,50 cm² (Silva
        // dá 11,52, com fyd arredondado). Sem pilar, o apoio conta com a espessura e fica a pendência do detalhamento.
        var deepForces = new Forces([new(0, 0, 0, 1000, 0, 0, 0), new(1, 0, 0, 0, 0, 500, 0), new(2, 0, 0, -1000, 0, 0, 0)]);
        var deep = new ConcreteMemberDesigner().Check(Simple(2), deepForces).Single();
        var stm = deep.Checks.Single(c => c.Id == "VIGA_PAREDE");
        Assert.DoesNotContain(deep.Checks, c => c.Id is "FLEXAO" or "CORTANTE");
        Assert.Equal(11.52, stm.Trail.All().SelectMany(t => t.Symbols).Single(x => x.Name == "As").Value * 1e4, 1);
        Assert.Equal(CheckStatus.Ok, deep.Status);
        // Com torção, as bielas levam também a dela: VSd/VRd2 + TSd/TRd2 (NBR 6118:2023, 17.7.2.2), na seção do apoio. Com 400 kN·m não passa.
        MemberCheck Twisted(double t) => new ConcreteMemberDesigner().Check(Simple(2), new Forces([new(0, 0, 0, 1000, t, 0, 0), new(1, 0, 0, 0, t, 500, 0), new(2, 0, 0, -1000, t, 0, 0)]))
            .Single().Checks.Single(c => c.Id == "TORCAO");
        double Value(MemberCheck k, string name) => k.Trail.All().SelectMany(t => t.Symbols).Single(x => x.Name == name).Value;
        var twist = Twisted(100);
        Assert.Equal(1000 / BeamShear.ModelI(0.30, 1.95, 0, new ConcreteDesignParameters(30)).VRd2 + 100 / Value(twist, "TRd2"), twist.Utilization, 0.01);
        Assert.True(Twisted(400).Utilization > 1);
        Assert.Contains(deep.Pending(), n => n.Id == "VIGA_PAREDE_DETALHAMENTO");
        Assert.Contains(deep.Pending(), n => n.Id == "VIGA_PAREDE_APOIO");
        Assert.True(RectangularBeamFlexure.Design(0.30, 2, 1.94, 0.06, 500, new ConcreteDesignParameters(30)).As * 1e4 < 0.8 * 11.52);
        Assert.DoesNotContain(Check(Simple(0.80)).Notes, n => n.Id == "VIGA_PAREDE");

        // Contínua: o limite sobe para 3. Vão partido por um nó sem apoio: conta inteiro.
        StructuralModel Two(bool middleSupport, double h = 0.80)
        {
            var m = Simple(h, end: middleSupport);
            m.AddNode(3, 4, 0, 0);
            m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), m.Members.First().Section, m.Members.First().Material) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddSupport(Support.Pinned(m.GetNode(3)));
            return m;
        }

        Assert.Contains(Check(Two(true)).Checks, n => n.Id == "VIGA_PAREDE");
        Assert.DoesNotContain(Check(Two(false)).Notes, n => n.Id == "VIGA_PAREDE");

        // Parede de cascas sob o nó do meio apoia como pilar: o vão volta a 2 m (ℓ/h = 2,5 < 3) e é viga-parede.
        var walled = Two(false);
        var top = walled.GetNode(2);
        var (w1, w2, w3) = (walled.AddNode(5, 2, 0, -3), walled.AddNode(6, 2, 1, -3), walled.AddNode(7, 2, 1, 0));
        walled.AddShell(new ShellElement(1, top, w1, w2, w3, 0.20, walled.Members.First().Material));
        Assert.Contains(Check(walled).Checks, n => n.Id == "VIGA_PAREDE");

        // Viga transversal de mesma altura que atravessa o nó do meio pode ser apoio indireto: não encerra o vão, mas o
        // trecho de 2 m vira pendência. A que só morre no nó é apoiada por esta: sem pendência.
        StructuralModel Crossed(bool through, double h = 0.80)
        {
            var c = Two(false, h);
            var (sec, mat) = (c.Members.First().Section, c.Members.First().Material);
            c.AddNode(4, 2, 3, 0);
            c.AddMember(new Member(3, c.GetNode(2), c.GetNode(4), sec, mat) { Design = new MemberDesign { Role = MemberRole.Beam } });
            if (through)
            {
                c.AddNode(8, 2, -3, 0);
                c.AddMember(new Member(4, c.GetNode(8), c.GetNode(2), sec, mat) { Design = new MemberDesign { Role = MemberRole.Beam } });
            }
            return c;
        }

        var indirect = Check(Crossed(true));
        Assert.DoesNotContain(indirect.Notes, n => n.Id == "VIGA_PAREDE");
        Assert.Contains(indirect.Notes, n => n.Id == "VIGA_PAREDE_APOIO_INDIRETO" && PendingChecks.IsPending(n));
        Assert.DoesNotContain(Check(Crossed(false)).Notes, n => n.Id == "VIGA_PAREDE_APOIO_INDIRETO");

        // Vão de 4 m com h = 2,20 m partido no meio: viga-parede inteira. Atravessada por viga da mesma altura, que pode apoiá-la, não é verificada.
        Assert.Contains(Check(Two(false, 2.2)).Checks, c => c.Id == "VIGA_PAREDE");
        var crossed = Check(Crossed(true, 2.2));
        Assert.Contains(crossed.Notes, n => n.Id == "VIGA_PAREDE" && n.Kind == CriteriaIssueKind.Error);
        Assert.NotEqual(CheckStatus.Ok, crossed.Status);

        // Balanço de 1 m, h = 0,40, depois de um vão, com viga de borda na ponta (sacada): a ponta é solta, não apoio, e o
        // balanço (ℓ > d) não é viga-parede contínua (ℓ/h = 2,5 < 3 saía viga-parede).
        var balcony = Model(0.20, 0.40, MemberRole.Beam, 2);
        balcony.AddSupport(Support.Pinned(balcony.GetNode(1)));
        balcony.AddSupport(Support.Pinned(balcony.GetNode(2)));
        var (bs, bm) = (balcony.Members.First().Section, balcony.Members.First().Material);
        balcony.AddNode(3, 3, 0, 0);
        balcony.AddNode(4, 3, 2, 0);
        balcony.AddMember(new Member(2, balcony.GetNode(2), balcony.GetNode(3), bs, bm) { Design = new MemberDesign { Role = MemberRole.Beam } });
        balcony.AddMember(new Member(3, balcony.GetNode(3), balcony.GetNode(4), bs, bm) { Design = new MemberDesign { Role = MemberRole.Beam } });
        Assert.DoesNotContain(new ConcreteMemberDesigner().Check(balcony, new Forces([new(1, 0, 0, 10, 0, 10, 0)])).First(r => r.MemberId == 2).Notes,
            n => n.Id == "VIGA_PAREDE");

        // A mesma sacada com a viga de borda atravessando a ponta (dos dois lados): não se sabe quem apoia quem. Pendência
        // para conferir, não barra não verificada (achado da comparação com o Eberick, balanço de 1,05 m com h 0,40).
        balcony.AddNode(5, 3, -2, 0);
        balcony.AddMember(new Member(4, balcony.GetNode(5), balcony.GetNode(3), bs, bm) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var tip = new ConcreteMemberDesigner().Check(balcony, new Forces([new(1, 0, 0, 10, 0, 10, 0)])).First(r => r.MemberId == 2);
        Assert.DoesNotContain(tip.Notes, n => n.Id == "VIGA_PAREDE");
        Assert.Contains(tip.Notes, n => n.Id == "VIGA_PAREDE_APOIO_INDIRETO" && PendingChecks.IsPending(n));

        // Balanço mais curto que a altura útil é consolo (22.5.1.1).
        Assert.Contains(Check(Simple(0.80, 0.5, end: false)).Notes, n => n.Id == "VIGA_PAREDE" && n.Message.Contains("consolo"));
    }

    [Theory]
    [InlineData(0.60, false)] // a ponta de 22 cm fica dentro da meia altura de 30 cm do pilar
    [InlineData(0.40, true)]  // e aqui passa 2 cm da face dele
    public void A_stub_inside_the_column_is_not_a_corbel(double side, bool corbel)
    {
        // Viga de borda fora do eixo do pilar, ligada ao nó dele por um trecho de 22 cm: balanço e consolo (22.5) contam da face do pilar.
        var m = Model(0.30, 0.60, MemberRole.Beam, 0.22);
        var (section, material) = (m.Members.First().Section, m.Members.First().Material);
        m.AddNode(3, 0, 0, -3);
        m.AddNode(4, 0.22, 5, 0);
        m.AddSupport(Support.Fixed(m.GetNode(3)));
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(1), new RectangleSection(side, side).ToCoreSection(), material) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(3, m.GetNode(2), m.GetNode(4), section, material) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var r = new ConcreteMemberDesigner().Check(m, new Forces([new(0, 0, 0, 10, 0, 2, 0)])).First(x => x.MemberId == 1);
        Assert.Equal(corbel, r.Notes.Any(n => n.Id == "VIGA_PAREDE"));
        Assert.Equal(corbel ? CheckStatus.NotChecked : CheckStatus.Ok, r.Status);
    }

    [Fact]
    public void BeamWithTorsionChecksTheStrutsWithTheShearAtTheSamePoint()
    {
        // Viga 20 × 50, C30, TSd = 15 kN·m e VSd = 80 kN na ponta (17.7.2.2).
        var forces = new Forces([new(0, 0, 0, 80, 15, 0, 0), new(2.5, 0, 0, 0, 15, 50, 0), new(5, 0, 0, -80, 15, 0, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), forces));
        var c = new ConcreteDesignParameters(30);
        var t = BeamTorsion.Design(0.20, 0.50, ConcreteMemberDesigner.DetailBeam(Model(0.20, 0.50, MemberRole.Beam), 1, forces)!.TorsionCorner!.Value, 15, c);
        var expected = 80 / BeamShear.ModelI(0.20, 0.455, 80, c).VRd2 + 15 / t.TRd2;
        var k = r.Checks.Single(k => k.Id == "TORCAO");
        Assert.Equal(expected, k.Utilization, 9);
        Assert.Equal(0, k.X);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO");
    }

    [Fact]
    public void Viga_reprovada_pela_torcao_aponta_a_opcao_dos_15_por_cento()
    {
        // Viga 20 × 50, C30, TSd = 40 kN·m: bem acima de TRd2 (17.7.2.2), e a opção 14.6.6.2 desligada.
        var forces = new Forces([new(0, 0, 0, 80, 40, 0, 0), new(2.5, 0, 0, 0, 40, 50, 0), new(5, 0, 0, -80, 40, 0, 0)]);
        var model = Model(0.20, 0.50, MemberRole.Beam);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, forces));
        Assert.True(r.Checks.Single(k => k.Id == "TORCAO").Utilization > 1);
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_COMPATIBILIDADE" && n.Message.Contains("14.6.6.2") && n.Message.Contains("Configurações do concreto"));
        // Com a rigidez já em 15 %, o aviso some (a torção que sobra é de equilíbrio ou precisa de seção maior).
        var beam = model.Members.Single();
        model.RemoveMember(beam.Id);
        model.AddMember(new Member(beam.Id, beam.Start, beam.End, beam.Section, beam.Material) { Design = beam.Design, Modifiers = new StiffnessModifiers(Torsion: 0.15) });
        Assert.DoesNotContain(Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Notes, n => n.Id == "TORCAO_COMPATIBILIDADE");
    }

    [Theory]
    [InlineData(MemberRole.Beam, 1.0, true)]
    [InlineData(MemberRole.Beam, 1.01, false)]
    [InlineData(MemberRole.Column, 1.0, true)]
    [InlineData(MemberRole.Column, 1.01, false)]
    public void ShortMemberWithTorsionKeepsTheShearBelowSeventyPercentOfTheStruts(MemberRole role, double length, bool limited)
    {
        // NBR 6118:2023, 17.5.1.2: em trecho de até 2h com torção, VSd ≤ 0,7·VRd2, também com a torção pequena que o aço
        // dispensaria. 20 × 50 de C30, VSd = 200 kN e TSd = 0,5 kN·m; sem torção o limite não vale.
        MemberCheckResult Check(double t) => new ConcreteMemberDesigner().Check(Model(0.20, 0.50, role, length),
            new Forces([new(0, role == MemberRole.Column ? -300 : 0, 0, 200, t, 0, 0), new(length, role == MemberRole.Column ? -300 : 0, 0, 200, t, 10, 0)])).Single();
        var r = Check(0.5);
        Assert.Equal(limited, r.Checks.Any(k => k.Id == "TORCAO_TRECHO_CURTO"));
        Assert.DoesNotContain(Check(0).Checks, k => k.Id == "TORCAO_TRECHO_CURTO");
        if (limited)
            Assert.Equal(r.Checks.First(k => k.Id == "CORTANTE").Utilization / 0.7, r.Checks.Single(k => k.Id == "TORCAO_TRECHO_CURTO").Utilization, 9);
    }

    [Fact]
    public void ColumnFindsTheSteelThatBalancesTheTotalMoment()
    {
        // Pilar 30 × 30 de 4 m (λ = 46 > λ1), C30, Nd = 1200 kN e 60 kN·m em torno de y nas duas pontas.
        var forces = new Forces([new(0, -1200, 0, 0, 0, 60, 0), new(4, -1200, 0, 0, 0, 60, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.30, 0.30, MemberRole.Column, 4), forces));
        var k = Assert.Single(r.Checks);
        Assert.Equal(CheckStatus.Ok, r.Status);
        var c = new ConcreteDesignParameters(30);
        var total = ColumnSecondOrder.Design(0.30, 0.30, 4, 1200, 60, 60, c).MdTotal;
        Assert.True(total > 60);
        // 15.3.2 e Figura 15.2: na oblíqua a outra direção leva só a 2ª ordem dos momentos da análise (nulos aqui); o mínimo de
        // 11.3.3.4.3, com 2ª ordem, entra em duas flexões compostas normais isoladas.
        var other = ColumnSecondOrder.Design(0.30, 0.30, 4, 1200, 0, 0, c, minimumFloor: false).MdTotal;
        var minimum = ColumnSecondOrder.Design(0.30, 0.30, 4, 1200, 0, 0, c).MdTotal;
        var asReq = k.Trail.Symbols.Single(x => x.Name == "As").Value * 1e-4;
        // Com a armadura achada a seção fica no limite (≤ 1), e com 10 % a menos não passa.
        RectangularColumnSection Section(double a)
        {
            var (x, y) = (0.15 - 0.045, 0.15 - 0.045);
            return new(0.30, 0.30, [new(-x, -y, a / 8), new(x, -y, a / 8), new(x, y, a / 8), new(-x, y, a / 8),
                new(0, -y, a / 8), new(0, y, a / 8), new(-x, 0, a / 8), new(x, 0, a / 8)], c);
        }
        double U(double a) => Ellipse(minimum, minimum).Select(p => Section(a).Utilization(1200, p.Y, p.Z))
            .Append(Section(a).Utilization(1200, total, other)).Max();
        Assert.True(other < minimum);
        Assert.True(U(asReq) <= 1.0 + 1e-9);
        Assert.True(U(0.9 * asReq) > 1.0);
    }

    [Fact]
    public void Column_buckling_length_runs_to_the_next_node_braced_in_that_direction()
    {
        // NBR 6118:2023, 15.6: ℓe vai de travamento a travamento. Pilar 30 × 30 de dois lances de 3 m, com viga só em X no
        // nível intermediário e vigas em X e Y no topo: em X (λy) ℓe = 3 m; em Y (λz) nada trava o nó do meio e ℓe = 6 m,
        // λz = 6·√12/0,30 = 69,3 (com 3 m seria 34,6, abaixo de λ1 e sem 2ª ordem).
        var m = Model(0.30, 0.30, MemberRole.Column, 3);
        var (sec, mat) = (m.Members.First().Section, m.Members.First().Material);
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddNode(3, 0, 0, 6);
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), sec, mat) { Design = new MemberDesign { Role = MemberRole.Column } });
        var beam = new RectangleSection(0.15, 0.40).ToCoreSection();
        var id = 3;
        foreach (var (at, x, y) in new[] { (2, 4.0, 0.0), (3, 4.0, 0.0), (3, 0.0, 4.0) })
        {
            var q = m.AddNode(10 + id, x, y, m.GetNode(at).Z);
            m.AddSupport(Support.Fixed(q));
            m.AddMember(new Member(id++, m.GetNode(at), q, beam, mat) { Design = new MemberDesign { Role = MemberRole.Beam } });
        }

        var r = new ConcreteMemberDesigner().Check(m, new Forces([new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)]), [1]).Single();
        var k = r.Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        double Get(string n) => k.Trail.Symbols.Single(x => x.Name == n).Value;
        Assert.Equal(3, Get("ℓe,y"), 9);
        Assert.Equal(6, Get("ℓe,z"), 9);
        Assert.Equal(6 * Math.Sqrt(12) / 0.30, Get("λz"), 6);
        Assert.Contains(r.Notes, n => n.Id == "FLAMBAGEM_SEM_TRAVAMENTO" && n.Message.Contains("torno de z"));

        // Com laje no nível do meio (diafragma), o nó fica travado nas duas direções.
        m.SetPlate(new Plate(1, [new(-1, -1, 3), new(4, -1, 3), new(4, 4, 3), new(-1, 4, 3)], 0.10, mat, 0.5));
        var slab = new ConcreteMemberDesigner().Check(m, new Forces([new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)]), [1]).Single();
        Assert.Equal(3, slab.Checks.Single(c => c.Id == "FLEXO_COMPRESSAO").Trail.Symbols.Single(x => x.Name == "ℓe,z").Value, 9);
    }

    [Fact]
    public void Column_with_a_free_top_buckles_with_twice_its_length()
    {
        // NBR 6118:2023, 15.6: engastado na base e livre no topo, ℓe = 2ℓ; 15.8.2 c: αb = 1 (limite de cima do balanço).
        // 40 × 40, ℓ = 4 m: λ = 8·√12/0,40 = 69,3. Nd = 800 kN e 60 kN·m na base (e1 = 7,5 cm):
        // ν = 800/(0,16·30000/1,4) = 0,2333; 1/r = 0,005/0,40 = 0,0125 (ν + 0,5 < 1); M = 60 + 800·8²/10·0,0125 = 124 kN·m.
        var m = Model(0.40, 0.40, MemberRole.Column, 4);
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        var forces = new Forces([new(0, -800, 0, 0, 0, 60, 0), new(4, -800, 0, 0, 0, 0, 0)]);
        var r = new ConcreteMemberDesigner().Check(m, forces).Single();
        double Get(string n) => r.Checks.Single(c => c.Id == "FLEXO_COMPRESSAO").Trail.Symbols.Single(x => x.Name == n).Value;
        Assert.Equal((8.0, 8.0), (Math.Round(Get("ℓe,y"), 9), Math.Round(Get("ℓe,z"), 9)));
        Assert.Equal(124, Get("Md,tot,y"), 6);
        Assert.Equal(2, r.Notes.Count(n => n.Id == "FLAMBAGEM_TOPO_LIVRE"));
        Assert.True(ConcreteMemberDesigner.HasFreeTop(m, m.GetMember(1)));

        // Laje sobre o topo, também a inclinada: trava as duas direções.
        foreach (var rise in new[] { 0.0, 0.5 })
        {
            m.SetPlate(new Plate(1, [new(-1, -1, 4 - rise), new(1, -1, 4 + rise), new(1, 1, 4 + rise), new(-1, 1, 4 - rise)], 0.10, m.Members.First().Material, 0.5));
            Assert.False(ConcreteMemberDesigner.HasFreeTop(m, m.GetMember(1)));
        }
    }

    private static StructuralModel Storeys(double b, double h, double roll = 0)
    {
        var m = Model(0.50, 0.60, MemberRole.Column, 3);
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddNode(3, 0, 0, 6);
        foreach (var n in new[] { 2, 3 }) // travado nos pisos
            m.AddSupport(new Support(m.GetNode(n), [true, true, false, false, false, false]));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), new RectangleSection(b, h).ToCoreSection(), m.Members.First().Material) { RollAngle = roll, Design = new MemberDesign { Role = MemberRole.Column } });
        return m;
    }

    [Theory]
    [InlineData(0.30, 0.70, 0, false, true)]
    [InlineData(0.50, 0.60, 0, false, false)]
    [InlineData(0.30, 0.40, 0, false, false)]
    [InlineData(0.30, 0.90, 0, true, false)] // 15 cm para fora: longe demais para a espera alcançar a barra
    [InlineData(0.30, 0.70, 0.3, true, false)] // girado: sem seção comum retangular
    public void Column_with_a_wider_storey_above_is_checked_or_pending(double b, double h, double roll, bool pending, bool check)
    {
        var r = new ConcreteMemberDesigner().Check(Storeys(b, h, roll), new Forces([new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)]), [1]).Single();
        Assert.Equal(pending, r.Pending().Any(n => n.Id == "PILAR_LANCE_MAIOR"));
        Assert.Equal(check, r.Checks.Any(c => c.Id == "LANCE_DE_CIMA_MAIOR"));
    }

    [Fact]
    public void Wider_storey_above_passes_through_the_common_section()
    {
        // Lance de 30 × 70 sobre o de 50 × 60: seção comum 30 × 60 no nó, com as esperas dentro dela.
        var m = Storeys(0.30, 0.70);
        MemberCheck At(double n, double my) => new ConcreteMemberDesigner().Check(m, new Forces([new(0, -n, 0, 0, 0, my, 0), new(3, -n, 0, 0, 0, my, 0)]), [1]).Single()
            .Checks.Single(c => c.Id == "LANCE_DE_CIMA_MAIOR");
        double Get(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;
        var c = At(2000, 0);
        Assert.Equal((0.30, 0.60), (Math.Round(Get(c, "b"), 9), Math.Round(Get(c, "h"), 9)));
        // Compressão com o momento mínimo: 0,015 + 0,03·0,60 = 3,3 cm e 0,015 + 0,03·0,30 = 2,4 cm (NBR 6118:2023, 11.3.3.4.3).
        Assert.Contains(new[] { Math.Abs(Get(c, "Md,y")) / 2000, Math.Abs(Get(c, "Md,z")) / 2000 }, e => Math.Abs(e - 0.033) < 1e-9 || Math.Abs(e - 0.024) < 1e-9);
        // Mörsch, por equilíbrio: cada metade de N desvia de a0/4 para a/4 na altura a/2, Z = (N/2)·(a − a0)/4/(a/2) = 0,25·2000·(1 − 60/70).
        Assert.Equal(0.25 * 2000 * (1 - 60.0 / 70), Get(c, "Zd"), 6);
        Assert.Equal(Get(c, "Zd") / 435e3 * 1e4, Get(c, "Ast,nec"), 6);
        Assert.True(c.Ok);

        // Concreto de 30 × 60 no limite: η cresce com a carga e reprova.
        Assert.False(At(6500, 0).Ok);

        // As esperas ficam dentro dos dois contornos: nenhuma barra sai do pilar de baixo.
        var bars = ConcreteMemberDesigner.ColumnRebars(m, 1, new Forces([new(0, -2000, 0, 0, 0, 0, 0), new(3, -2000, 0, 0, 0, 0, 0)]))!.Bars;
        Assert.Contains(bars, x => x.Mark == "N4");
        var ys = m.GetMember(1).LocalAxes();
        foreach (var p in bars.Where(x => x.Mark is "N1" or "N4").SelectMany(x => x.Points))
        {
            var (y, z) = (p.X * ys[1, 0] + p.Y * ys[1, 1], p.X * ys[2, 0] + p.Y * ys[2, 1]);
            Assert.True(Math.Abs(y) < 0.25 - 0.03 && Math.Abs(z) < 0.30 - 0.03, $"{y:0.000} {z:0.000}");
        }
    }

    [Fact]
    public void Column_check_uses_the_bars_where_the_detailing_places_them()
    {
        // Pilar 47 do prédio de Paiva (27/12): 20 × 50, 8 φ 25, a verificação dava 0,97 com as barras a cobrimento + 1,5 cm,
        // e a envoltória com as barras no lugar (cobrimento + estribo + φ/2 = 4,88 cm) dava 1,01. Aqui, pilar curto 20 × 50
        // de C25 (λ = 1·√12/0,20 = 17, sem 2ª ordem), Nd = 1950 kN e só o momento mínimo de 11.3.3.4.3: o aproveitamento é
        // o da seção com as barras e o estribo que DetailColumn adota, nas posições de ColumnDetailing.Positions.
        var m = Model(0.20, 0.50, MemberRole.Column, 1, "C25");
        var forces = new Forces([new(0, -1950, 0, 0, 0, 0, 0), new(1, -1950, 0, 0, 0, 0, 0)]);
        var k = new ConcreteMemberDesigner().Check(m, forces).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        var detail = ConcreteMemberDesigner.DetailColumn(m, 1, forces)!;
        Assert.True(detail.Bars.Diameter >= 0.025, $"{detail.Bars.Count} φ {detail.Bars.Diameter}");
        Assert.Equal(detail.Bars.Area * 1e4, k.Trail.Symbols.Single(x => x.Name == "As,adot").Value, 9);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var concrete = new ConcreteDesignParameters(25);
        RectangularColumnSection Layout(IEnumerable<(double Y, double Z)> at) =>
            new(0.20, 0.50, [.. at.Select(p => new ReinforcingBar(p.Y - 0.10, p.Z - 0.25, detail.Bars.Area / detail.Bars.Count))], concrete);
        var placed = Layout(Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(0.20, 0.50, cover, detail.Stirrups.Diameter, detail.Bars.Diameter, detail.Bars.Count));
        // Mínimo 1950·(0,015 + 0,03·h) em cada direção, pela elipse de 15.3.2.
        double U(RectangularColumnSection s) => Ellipse(1950 * (0.015 + 0.03 * 0.50), 1950 * (0.015 + 0.03 * 0.20)).Max(p => s.Utilization(1950, p.Y, p.Z));
        Assert.Equal(U(placed), k.Utilization, 9);
        Assert.True(k.Utilization <= 1);
        // A posição antiga (cobrimento + 1,5 cm) dá menos: a diferença que a correção tira.
        var old = Layout(Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(0.20, 0.50, cover + 0.015, 0, 0, detail.Bars.Count));
        Assert.True(U(old) < U(placed));
    }

    [Fact]
    public void Column_check_follows_the_middle_bars_moved_out_of_the_way_of_the_beam()
    {
        // Pilar 20 × 50 de C25 com viga de 20 cm chegando no meio da face de 50: as duas barras do meio dessas faces andam para o
        // mesmo lado, para a barra da viga passar, e a seção deixa de ser simétrica (prédio de Paiva, 28/12: até 4,4 % a menos de
        // resistência do que com elas no centro). O aproveitamento é o pior dos quatro sentidos de (My, Mz) em 17.2.2, porque o
        // mínimo de 11.3.3.4.3 vale para os dois lados.
        var m = Model(0.20, 0.50, MemberRole.Column, 3, "C25");
        var column = m.GetMember(1);
        var axes = column.LocalAxes();
        var beam = m.AddNode(3, column.End.X + 4 * axes[1, 0], column.End.Y + 4 * axes[1, 1], column.End.Z + 4 * axes[1, 2]);
        m.AddMember(new Member(2, column.End, beam, new RectangleSection(0.20, 0.50).ToCoreSection(), column.Material) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(8, 0.025) }];
        var forces = new Forces([new(0, -1800, 0, 0, 0, 0, 0), new(3, -1800, 0, 0, 0, 0, 0)]);
        var detail = ConcreteMemberDesigner.DetailColumn(m, 1, forces, new(8, 0.025))!;

        var concrete = new ConcreteDesignParameters(25);
        RectangularColumnSection Section(IEnumerable<(double Y, double Z)> at) =>
            new(0.20, 0.50, [.. at.Select(p => new ReinforcingBar(p.Y - 0.10, p.Z - 0.25, detail.Bars.Area / 8))], concrete);
        var middle = detail.Positions.Where(p => p.Z is > 0.10 and < 0.40 && Math.Abs(p.Y - 0.10) > 0.04).Select(p => p.Z - 0.25).ToList();
        Assert.Equal(2, middle.Count);
        Assert.Equal(middle[0], middle[1], 9);
        Assert.True(Math.Abs(middle[0]) > 0.08, $"barra do meio a {middle[0]} m do centro");

        // λ = 3·√12/0,20 = 52: 2ª ordem pela curvatura aproximada; os momentos saem da própria verificação, em módulo.
        var points = ConcreteMemberDesigner.InteractionOf(m, 1, detail)!.Points;
        double U(RectangularColumnSection s) => points.Max(p => new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) }
            .Max(q => s.Utilization(p.Nd, q.Item1 * Math.Abs(p.My), q.Item2 * Math.Abs(p.Mz))));
        var centered = U(Section(Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(0.20, 0.50, detail.Cover, detail.Stirrups.Diameter, 0.025, 8)));
        Assert.Equal(U(Section(detail.Positions)), detail.Check.Utilization, 9);
        Assert.Equal(detail.Check.Utilization, points[0].Utilization, 9);
        Assert.True(detail.Check.Utilization > 1.01 * centered, $"{detail.Check.Utilization} contra {centered}");

        // As barras do desenho são as mesmas, e o espaçamento máximo (18.4.2.2) é o real, não o de barras no centro.
        var drawn = ConcreteMemberDesigner.ColumnRebars(m, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal)
            .Select(b => b.Points[0] - column.StartPoint).Select(v => v.X * axes[2, 0] + v.Y * axes[2, 1] + v.Z * axes[2, 2]).ToList();
        Assert.Equal(2, drawn.Count(z => Math.Abs(z - middle[0]) < 1e-6));
        var widest = detail.Checks.Single(c => c.Id == "ESPACAMENTO_MAXIMO").Provided;
        Assert.Equal(detail.Positions.Max(p => p.Z) - 0.25 + Math.Abs(middle[0]), widest, 9);

        // Barras gravadas trocadas com os mesmos esforços: a conta é refeita.
        m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(12, 0.020) }];
        Assert.NotEqual(detail.Check.Utilization, new ConcreteMemberDesigner().Check(m, forces, [1]).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO").Utilization, 6);
    }

    [Fact]
    public void Column_with_torsion_checks_the_struts_and_takes_its_steel_from_the_bars()
    {
        // Pilar 20 × 50 de C30, 3 m, Nd = 500 kN, Vz = 60 kN: a torção abaixo do limite de desprezo só avisa; acima dele soma
        // com a cortante nas bielas (NBR 6118:2023, 17.7.2.2), pede estribo (17.7.2.3) e tira Asl das barras (17.7.1.2).
        // As fórmulas de 17.5.1 têm conta fechada em BeamTorsionTests; aqui se confere o que a fachada leva até elas.
        var c = new ConcreteDesignParameters(30);
        MemberCheckResult Check(StructuralModel m, double t) => new ConcreteMemberDesigner().Check(m,
            new Forces([new(0, -500, 0, 60, t, 0, 0), new(3, -500, 0, 60, t, 0, 0)])).Single();
        var model = Model(0.20, 0.50, MemberRole.Column, 3);

        var limit = BeamTorsion.Threshold(0.20, 0.50, c);
        var light = Check(model, 0.9 * limit);
        Assert.Contains(light.Notes, n => n.Id == "TORCAO_DESPREZADA");
        Assert.DoesNotContain(light.Checks, k => k.Id == "TORCAO");

        const double T = 12;
        Assert.True(T > limit);
        var r = Check(model, T);
        var k = r.Checks.Single(x => x.Id == "TORCAO");
        double Get(string n) => k.Trail.Symbols.Single(x => x.Name == n).Value;
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces([new(0, -500, 0, 60, T, 0, 0), new(3, -500, 0, 60, T, 0, 0)]))!;
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var torsion = BeamTorsion.Design(0.20, 0.50, cover + detail.Stirrups.Diameter + detail.Bars.Diameter / 2, T, c);
        Assert.Equal(T / torsion.TRd2 + 60 / BeamShear.ModelI(0.20, 0.50 - cover - 0.015, 60, c).VRd2, k.Utilization, 9);
        Assert.Equal(torsion.Asl * 1e4, Get("Asl"), 9);
        Assert.Equal(torsion.Asl, detail.TorsionSteel, 12);

        // O estribo automático cobre o ramo, e a flexo-compressão conta com as barras sem Asl.
        Assert.True(Math.PI * Math.Pow(detail.Stirrups.Diameter, 2) / 4 / detail.Stirrups.Spacing >= Get("Aramo/s") * 1e-4 - 1e-12);
        Assert.True(detail.Checks.Single(x => x.Id == "ESTRIBO_TORCAO").Ok);
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(detail.Bars.Count, detail.Bars.Diameter) }];
        double Bending(double t) => Check(model, t).Checks.Single(x => x.Id == "FLEXO_COMPRESSAO").Utilization;
        Assert.True(Bending(T) > Bending(0.9 * limit));

        // Estribo gravado fraco reprova pelo ramo.
        model.Reinforcements = [new MemberReinforcement(1) { Stirrups = new StirrupSet(0.005, 0.19) }];
        var weak = Check(model, T);
        Assert.Equal(CheckStatus.Fails, weak.Status);
        Assert.Equal(weak.Checks.Single(x => x.Id == "TORCAO").Trail.Symbols.Single(x => x.Name == "Aramo/s").Value * 1e-4 / (Math.PI * 0.005 * 0.005 / 4 / 0.19),
            weak.Checks.Single(x => x.Id == "ARMADURA_ADOTADA").Utilization, 9);
    }

    [Fact]
    public void Column_over_four_percent_with_eight_bars_is_judged_by_the_saved_ones()
    {
        // Pilar 20 × 50 de C30, 1 m, Nd = 1500 kN e Mz no lado de 20 cm: as 8 barras do cálculo, com duas no meio do lado
        // de 20 cm, onde não ajudam, pedem mais de 4 % de Ac. As mesmas forças passam com 12 φ 20 (3,8 %) e não com 6 φ 20.
        // Antes o pilar saía reprovado por As/As,máx sem olhar as barras gravadas (NBR 6118:2023, 17.3.5.3.2).
        var model = Model(0.20, 0.50, MemberRole.Column, 1);
        MemberCheck Check(int count, double mz)
        {
            model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(count, 0.020) }];
            return new ConcreteMemberDesigner().Check(model, new Forces([new(0, -1500, 0, 0, 0, 0, mz), new(1, -1500, 0, 0, 0, 0, mz)]))
                .Single().Checks.Single(k => k.Id == "FLEXO_COMPRESSAO");
        }

        // O maior momento que as 12 barras levam, pela resistência da própria seção com elas no lugar.
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        ReinforcingBar[] At(int n) => [.. Reacao.Codes.Concrete.Detailing.ColumnDetailing.Positions(0.20, 0.50, cover, 0.005, 0.020, n)
            .Select(p => new ReinforcingBar(p.Y - 0.10, p.Z - 0.25, Math.PI * 1e-4))];
        var section = new RectangularColumnSection(0.20, 0.50, At(12), new ConcreteDesignParameters(30));
        var (low, high) = (0.0, 1000.0);
        for (var i = 0; i < 60; i++)
            (low, high) = section.Utilization(1500, 0, (low + high) / 2) <= 1 ? ((low + high) / 2, high) : (low, (low + high) / 2);

        var ok = Check(12, 0.99 * low);
        Assert.Equal(section.Utilization(1500, 0, 0.99 * low), ok.Utilization, 9);
        Assert.True(ok.Ok);
        Assert.False(Check(12, 1.01 * low).Ok);
        Assert.False(Check(6, 0.99 * low).Ok);
        // As 8 barras do cálculo passam de 4 %: é o caso em que nada era conferido.
        var edge = cover + 0.015;
        var (x, y, a) = (0.10 - edge, 0.25 - edge, 0.04 * 0.10 / 8);
        var eight = new RectangularColumnSection(0.20, 0.50, [new(-x, -y, a), new(x, -y, a), new(x, y, a), new(-x, y, a),
            new(0, -y, a), new(0, y, a), new(-x, 0, a), new(x, 0, a)], new ConcreteDesignParameters(30));
        Assert.True(eight.Utilization(1500, 0, 0.99 * low) > 1, $"{low} {eight.Utilization(1500, 0, 0.99 * low)}");
    }

    [Fact]
    public void ColumnAtMinimumSteelReportsTheEffortRatioAndNotAsOverAsMax()
    {
        // Pilar 30 × 30, C30, 3 m, Nd = 300 kN e My = 10 kN·m: As,mín = máx(0,15·Nd/fyd; 0,4 % Ac) = 3,6 cm² (17.3.5.3.1).
        // O aproveitamento é o esforço sobre a resistência da seção com as barras que o detalhamento adota para os 3,6 cm²
        // (4 φ 12,5 = 4,91 cm², 4 % acima de 6 φ 10 e com menos barras), não 3,6/36 = 0,10 nem a seção com os 3,6 cm² justos.
        var forces = new Forces([new(0, -300, 0, 0, 0, 10, 0), new(3, -300, 0, 0, 0, 10, 0)]);
        var k = new ConcreteMemberDesigner().Check(Model(0.30, 0.30, MemberRole.Column, 3), forces).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        double Get(string n) => k.Trail.Symbols.Single(x => x.Name == n).Value;
        Assert.Equal(3.6, Get("As"), 9);
        Assert.Equal(Get("η"), k.Utilization, 12);
        // Barras no lugar do detalhamento: cobrimento + estribo φ 5 + φ 12,5/2.
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.005 + 0.00625;
        Assert.Equal(4 * Math.PI * 0.0125 * 0.0125 / 4 * 1e4, Get("As,adot"), 9);
        var (x, y, a) = (0.15 - edge, 0.15 - edge, Math.PI * 0.0125 * 0.0125 / 4);
        var section = new RectangularColumnSection(0.30, 0.30, [new(-x, -y, a), new(x, -y, a), new(x, y, a), new(-x, y, a)], new ConcreteDesignParameters(30));
        // λ = 34,6 ≤ λ1: sem 2ª ordem. Oblíqua com os momentos da análise (10; 0) e a envoltória mínima de 15.3.2, elipse
        // com 300·(0,015 + 0,03·0,30) = 7,2 em cada direção.
        var expected = Ellipse(7.2, 7.2).Select(p => section.Utilization(300, p.Y, p.Z)).Append(section.Utilization(300, 10, 0)).Max();
        Assert.Equal(expected, k.Utilization, 9);
        Assert.InRange(k.Utilization, 0.15, 0.99);
    }

    [Fact]
    public void Column_governed_by_its_tension_steel_uses_the_smaller_axial_force_at_the_top()
    {
        // Solução fechada (17.2.2): pilar 40 × 40 pouco comprimido, com o momento no topo. A normal do topo, sem o peso do lance, alivia
        // menos o aço tracionado: a seção do topo, com 30 kN, pede mais que a mesma com os 60 kN do pé. λ = 52 < λ1 com e1/h alto: sem 2ª ordem.
        static MemberCheck Check(double top) => new ConcreteMemberDesigner().Check(Model(0.40, 0.40, MemberRole.Column, 6),
            new Forces([new(0, -60, 0, 0, 0, 0, 0), new(6, -top, 0, 0, 0, 150, 0)])).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        static double Get(MemberCheck k, string n) => k.Trail.Symbols.Single(x => x.Name == n).Value;
        var (light, even) = (Check(30), Check(60));
        Assert.Equal(30, Get(light, "Nd"), 9);
        Assert.Equal(6, light.X, 9);
        // A As achada com 30 kN é justa para o topo, e sobra para a normal do pé.
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var (x, a) = (0.20 - edge, Get(light, "As") * 1e-4 / 8);
        var section = new RectangularColumnSection(0.40, 0.40, [new(-x, -x, a), new(x, -x, a), new(x, x, a), new(-x, x, a),
            new(0, -x, a), new(0, x, a), new(-x, 0, a), new(x, 0, a)], new ConcreteDesignParameters(30));
        Assert.InRange(section.Utilization(30, 150, 0), 0.98, 1 + 1e-9);
        Assert.InRange(section.Utilization(60, 150, 0), 0, 0.98);
        Assert.True(Get(light, "As") > 1.02 * Get(even, "As"), $"{Get(light, "As")} {Get(even, "As")}");
    }

    [Fact]
    public void Column_with_a_large_service_moment_checks_the_crack_width_and_picks_bars_that_meet_it()
    {
        // 17.3.3.2 no pilar 40 × 40 com pouca normal: 4 φ 25 gravados passam no ELU e abrem mais que 0,3 mm (Tabela 13.4); nas automáticas
        // o programa procura as que atendem aos dois.
        MemberCheckResult Of(BarSet? saved)
        {
            var model = Model(0.40, 0.40, MemberRole.Column, 4);
            model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceFrequent });
            if (saved is { } s)
                model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = s }];
            return Assert.Single(new ConcreteMemberDesigner().Check(model, new TwoCombinations([new(0, -40, 0, 0, 0, 140, 0), new(4, -40, 0, 0, 0, 140, 0)], [new(0, -28, 0, 0, 0, 100, 0), new(4, -28, 0, 0, 0, 100, 0)])));
        }

        static MemberCheck Get(MemberCheckResult r, string id) => r.Checks.Single(c => c.Id == id);
        var thick = Of(new BarSet(4, 0.025));
        Assert.True(Get(thick, "FLEXO_COMPRESSAO").Ok);
        Assert.InRange(Get(thick, "FISSURACAO").Utilization, 1.001, 2);
        var auto = Of(null);
        Assert.InRange(Get(auto, "FISSURACAO").Utilization, 0.1, 1);
        Assert.True(Get(auto, "FLEXO_COMPRESSAO").Ok);
    }

    [Fact]
    public void Pilar_centrado_verifica_o_momento_minimo_em_cada_direcao_isolada()
    {
        // NBR 6118:2023, 15.3.2 e Figuras 11.3 e 15.2: a seção precisa englobar a envoltória mínima, elipse que passa por
        // M1d,mín em cada direção principal; os dois mínimos não atuam juntos (o canto do retângulo).
        // Pilar 30 × 30 de 3 m (λ = 34,6 ≤ λ1 = 35), C30, só Nd = 1600 kN: M1d,mín = 1600·(0,015 + 0,03·0,30) = 38,4 kN·m.
        var forces = new Forces([new(0, -1600, 0, 0, 0, 0, 0), new(3, -1600, 0, 0, 0, 0, 0)]);
        var k = new ConcreteMemberDesigner().Check(Model(0.30, 0.30, MemberRole.Column, 3), forces).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
        var asReq = k.Trail.Symbols.Single(x => x.Name == "As").Value * 1e-4;
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        RectangularColumnSection Section(double total)
        {
            var (x, y, a) = (0.15 - edge, 0.15 - edge, total / 8);
            return new(0.30, 0.30, [new(-x, -y, a), new(x, -y, a), new(x, y, a), new(-x, y, a),
                new(0, -y, a), new(0, y, a), new(-x, 0, a), new(x, 0, a)], new ConcreteDesignParameters(30));
        }
        Assert.True(asReq > ColumnDetailing.MinimumSteel(1600, 0.09));
        double U(double a) => Ellipse(38.4, 38.4).Max(p => Section(a).Utilization(1600, p.Y, p.Z));
        Assert.True(U(asReq) <= 1 + 1e-9);
        Assert.True(U(0.9 * asReq) > 1);
        // Com os dois mínimos juntos a mesma armadura não passaria: era o excesso que reprovava pilares centrais.
        Assert.True(Section(asReq).Utilization(1600, 38.4, 38.4) > 1);
    }

    // Pontos da envoltória mínima conferidos pelo programa: os dois eixos e 22,5°, 45° e 67,5°.
    private static IEnumerable<(double Y, double Z)> Ellipse(double y, double z) =>
        new[] { 0.0, 22.5, 45, 67.5, 90 }.Select(d => d * Math.PI / 180).Select(t => (y * Math.Cos(t), z * Math.Sin(t)));

    private sealed class TwoCombinations(SectionForces[] ultimate, SectionForces[] quasiPermanent) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? ultimate : quasiPermanent;
    }

    private sealed class WithDeflection(SectionForces[] ultimate, SectionForces[] quasiPermanent, double deflection) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? ultimate : quasiPermanent;
        public double? Deflection(int memberId, string combination) => combination == "QP" ? deflection : null;
    }

    private sealed class Overhang(SectionForces[] ultimate, SectionForces[] quasiPermanent, double deflection) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? ultimate : quasiPermanent;
        public double? Deflection(int memberId, string combination) => combination == "QP" ? deflection : null;
        public double DeflectionSpanFactor(int memberId) => 2;
    }

    private static double Area(int count, double phi) => count * Math.PI * phi * phi / 4;

    // Barras gravadas (3 φ16 em cima, 2 φ10 embaixo): a flecha tem de usar estas, e não a As calculada no ELU.
    private static readonly MemberReinforcement Saved = new(1) { Bottom = new BarSet(2, 0.010), Top = new BarSet(3, 0.016) };

    // A parte da flexão do balanço (∫M·(3 − x)dx/EcIc, à mão: 180 − 1,5·M da ponta) leva a rigidez e a fluência dele, com ρ' das
    // barras de baixo no engaste (17.3.2.1.2; MacGregor, 6ª ed., eq. 9-13); o resto dos 4 mm é giro do apoio, só com a fluência.
    // Balanço 20 × 50 de 3 m, C30, com −60 kN·m no engaste na QP (−90 no ELU) e flecha elástica de 4 mm. Todo negativo, a seção
    // crítica é a do engaste e a rigidez de Branson dela vale na barra inteira (NBR 6118:2023, 17.3.2.1.1); com momento positivo
    // na ponta (+20), ela vale até onde o diagrama linear cruza o zero, 3·60/80 = 2,25 m. Antes valia só em 0,15·ℓ.
    [Theory]
    [InlineData(false, 0, 3.0)]
    [InlineData(true, 0, 3.0)]
    [InlineData(false, 20, 2.25)]
    [InlineData(true, 20, 2.25)]
    public void OverhangDeflectionTakesTheCrackedStiffnessOverTheWholeHoggingStretch(bool rootAtEnd, double tip, double stretch)
    {
        var model = Model(0.20, 0.50, MemberRole.Beam, 3);
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        SectionForces[] Line(double root, double free) => [.. Enumerable.Range(0, 7).Select(i => i / 6.0)
            .Select(t => new SectionForces(3 * t, 0, 0, 0, 0, rootAtEnd ? free + (root - free) * t : root + (free - root) * t, 0))];
        model.Reinforcements = [Saved];
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model, new Overhang(Line(-90, 1.5 * tip), Line(-60, tip), 0.004))).Checks.Single(c => c.Id == "FLECHA");

        var c = new ConcreteDesignParameters(30);
        // Altura útil até o centro das barras gravadas, 3 φ 16 em cima e 2 φ 10 embaixo; a da folha de flexão, até uma barra de 20 mm.
        var stirrup = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.005;
        var (d, top, bottom) = (0.50 - stirrup - 0.010, 0.50 - stirrup - 0.008, 0.50 - stirrup - 0.005);
        var ecs = model.GetMember(1).Material.ElasticModulus;
        var neg = BeamDeflection.Stiffness(0.2, 0.5, top, Area(3, 0.016), 60, c, ecs);
        var pos = BeamDeflection.Stiffness(0.2, 0.5, bottom, Area(2, 0.010), tip, c, ecs);
        Assert.False(neg.Uncracked);
        var ei = (neg.EI * stretch + pos.EI * (3 - stretch)) / 3;
        var flexure = (180 - 1.5 * tip) / (ecs * neg.Ic);
        var total = flexure * ecs * neg.Ic / ei * (1 + BeamDeflection.CreepFactor(1, Area(2, 0.010) / (0.2 * d))) + (0.004 - flexure) * (1 + BeamDeflection.CreepFactor(1));
        Assert.Equal(total / (6 / 250.0), check.Utilization, 9);
    }

    // NBR 6118:2023, 17.5.1.4.1: c1 vai da face lateral ao eixo da barra do canto. A verificação usa o do detalhamento (ou da
    // armadura gravada): cobrimento + φt + φ/2, e não um valor fixo.
    [Theory]
    [InlineData(0.005, 0.010)]
    [InlineData(0.010, 0.025)]
    public void Torcao_usa_o_centro_da_barra_do_canto(double phiT, double phi)
    {
        SectionForces[] stations = [new(0, 0, 0, 60, 14, -40, 0), new(2.5, 0, 0, 0, 14, 40, 0), new(5, 0, 0, -60, 14, -40, 0)];
        var c = new ConcreteDesignParameters(30);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var model = Model(0.20, 0.50, MemberRole.Beam);
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(2, phi), Top = new BarSet(2, 0.010), Stirrups = new StirrupSet(phiT, 0.10) }];
        var forces = new Forces(stations);
        var t = BeamTorsion.Design(0.20, 0.50, cover + phiT + phi / 2, 14, c);
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Checks.Single(k => k.Id == "TORCAO");
        double Of(string name) => check.Trail.Symbols.Single(s => s.Name == name).Value;
        Assert.Equal(cover + phiT + phi / 2, Of("c1"), 9);
        Assert.Equal(t.A90PerS * 1e4, Of("A90/s"), 9);
        Assert.Equal(60 / BeamShear.ModelI(0.20, 0.455, 60, c).VRd2 + 14 / t.TRd2, check.Utilization, 9);

        // Sem armadura gravada, o detalhamento e a verificação ficam no mesmo c1, o das barras escolhidas.
        model.Reinforcements = [];
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        Assert.Equal(cover + detail.Stirrups.Diameter + Math.Max(detail.Bottom.Diameter, detail.Top!.Diameter) / 2, detail.TorsionCorner!.Value, 9);
        Assert.Equal(detail.TorsionCorner.Value, Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces(stations))).Checks.Single(k => k.Id == "TORCAO")
            .Trail.Symbols.Single(s => s.Name == "c1").Value, 9);
    }

    [Fact]
    public void ContinuousBeamDeflectionWeightsTheStiffnessOfEachStretch()
    {
        // Vão interno de viga contínua 20 × 50, 6 m, C30: na QP −30 kN·m nos apoios e +20 kN·m no meio, flecha elástica do
        // cálculo 4 mm. Figura 17.3 da NBR 6118:2023: (EI)eq = [(EI)1·a1 + (EI)0·a0 + (EI)2·a2]/ℓ com a1 = a2 = 0,15·ℓ,
        // cada trecho com a sua armadura (a adotada) e o seu Ma, e αf com ρ' das barras de cima que passam no meio. Flecha total = δel·Ecs·Ic/(EI)eq·(1 + αf).
        var model = Model(0.20, 0.50, MemberRole.Beam, 6);
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        var forces = new WithDeflection([new(0, 0, 0, 50, 0, -60, 0), new(3, 0, 0, 0, 0, 40, 0), new(6, 0, 0, -50, 0, -60, 0)],
            [new(0, 0, 0, 25, 0, -30, 0), new(3, 0, 0, 0, 0, 20, 0), new(6, 0, 0, -25, 0, -30, 0)], -0.004);
        model.Reinforcements = [Saved];
        var over = ConcreteMemberDesigner.DetailBeam(model, 1, forces, new(2, 0.010), new(3, 0.016))!.Result.Bars
            .Where(k => !k.Bottom && k.Start <= 3 && k.End >= 3).Sum(k => Area(k.Quantity, k.Diameter));
        Assert.True(over > 0);
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Checks.Single(c => c.Id == "FLECHA");

        var c = new ConcreteDesignParameters(30);
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var d = 0.50 - edge;
        var ecs = model.GetMember(1).Material.ElasticModulus;
        var neg = BeamDeflection.Stiffness(0.2, 0.5, d, Area(3, 0.016), 30, c, ecs);
        var pos = BeamDeflection.Stiffness(0.2, 0.5, d, Area(2, 0.010), 20, c, ecs);
        var ei = (neg.EI * 0.9 + pos.EI * 4.2 + neg.EI * 0.9) / 6;
        Assert.Equal(ei, BeamDeflection.WeightedStiffness(6, neg.EI, 0.9, pos.EI, neg.EI, 0.9), 6);
        var total = 0.004 * ecs * pos.Ic / ei * (1 + BeamDeflection.CreepFactor(1, over / (0.2 * d)));
        Assert.Equal(total / (6 / 250.0), check.Utilization, 9);
    }

    // Caso de peso próprio com 40 % dos momentos e da flecha da quase permanente.
    private sealed class WithSelfWeight(IDesignForces inner, double share) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => inner.Stations(memberId, combination);
        public double? Deflection(int memberId, string combination) => inner.Deflection(memberId, combination);
        public (double Z, double Y)? CaseDeflectionLocal(int memberId, string loadCase) => (Math.Abs(share) * 0.004, 0);
        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x)
        {
            var f = inner.Stations(memberId, "QP").Single(s => s.X == x);
            return f with { My = share * f.My };
        }
    }

    [Theory]
    [InlineData(0.0301, 0.024, 6, 0.010)] // falta 6,1 mm: 10 mm
    [InlineData(0.029, 0.024, 6, 0.005)]
    [InlineData(0.024, 0.024, 6, 0)]
    [InlineData(0.060, 0.024, 6, 0.017)] // ℓ/350 = 17,14 mm, para baixo em mm
    public void Camber_is_what_is_missing_up_to_span_over_350(double total, double allowed, double span, double expected) =>
        Assert.Equal(expected, Reacao.Codes.Concrete.Beams.BeamDeflection.Camber(total, allowed, span), 9);

    [Fact]
    public void Camber_and_typed_creep_change_the_beam_deflection_check()
    {
        // NBR 6118:2023, Tabela 13.3 (nota da contraflecha) e 17.3.2.1.2, sobre a viga contínua 20 × 50 de 6 m do teste acima.
        MemberCheck Run(double elastic, params (string Key, string Value)[] options)
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, 6);
            var old = model.GetMember(1);
            model.RemoveMember(1);
            model.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.CastInPlaceConcrete, old.Design!) { Options = options.ToDictionary(o => o.Key, o => o.Value) });
            model.AddMember(new Member(1, old.Start, old.End, old.Section, old.Material) { Criterion = new CriterionLink("Viga") });
            var weight = new LoadCase("PP", true);
            model.AddLoadCase(weight);
            model.AddCombination(new LoadCombination("QP", [(weight, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
            return Assert.Single(new ConcreteMemberDesigner().Check(model, new WithDeflection(
                [new(0, 0, 0, 50, 0, -60, 0), new(3, 0, 0, 0, 0, 40, 0), new(6, 0, 0, -50, 0, -60, 0)],
                [new(0, 0, 0, 25, 0, -30, 0), new(3, 0, 0, 0, 0, 20, 0), new(6, 0, 0, -25, 0, -30, 0)], elastic))).Checks.Single(c => c.Id == "FLECHA");
        }

        double S(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;
        var plain = Run(-0.0115);
        Assert.True(plain.Utilization > 1, $"{plain.Utilization}");
        var camber = Run(-0.0115, (ConcreteCriteriaKeys.Camber, "true"));
        Assert.Equal(S(plain, "δ"), S(camber, "δ"));
        Assert.True(camber.Utilization <= 1 && S(camber, "δc") is > 0 and <= 6.0 / 350);
        Assert.Equal((S(plain, "δ") - S(camber, "δc")) / 0.024, camber.Utilization, 9);
        Assert.Equal(S(plain, "δ") / (1 + S(plain, "αf")) * 3.5, S(Run(-0.0115, (ConcreteCriteriaKeys.FixedCreep, "2.5")), "δ"), 9);
    }

    [Fact]
    public void Deflection_after_the_wall_takes_only_the_immediate_self_weight_out_of_the_final_one()
    {
        // NBR 6118:2023, Tabela 13.3 (ℓ/500 e 10 mm depois da parede de alvenaria) e 17.3.2.1, conta à mão sobre a viga
        // contínua 20 × 50 de 6 m do teste acima: flecha final menos a imediata do peso próprio (40 % da quase permanente).
        MemberCheckResult Run(DeflectionLimit? active, double share = 0.4, bool wallInTheCase = false, double length = 6, string? line = null)
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, length);
            var old = model.GetMember(1);
            model.RemoveMember(1);
            model.AddMember(new Member(1, old.Start, old.End, old.Section, old.Material) { Design = old.Design! with { Deflection = active is null ? null : new DeflectionLimits { Active = active } } });
            var weight = new LoadCase("PP", true);
            if (wallInTheCase)
                weight.Add(new NodalLoad(old.End, 0, 0, -1, 0, 0, 0));
            model.AddLoadCase(weight);
            if (line is not null)
            {
                var carried = new LoadCase(line) { Nature = LoadNature.Permanent };
                carried.Add(new MemberUniformLoad(model.GetMember(1), LoadDirection.GlobalZ, -5));
                model.AddLoadCase(carried);
            }

            model.AddCombination(new LoadCombination("QP", [(weight, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
            var mid = length / 2;
            return Assert.Single(new ConcreteMemberDesigner().Check(model, new WithSelfWeight(new WithDeflection(
                [new(0, 0, 0, 50, 0, -60, 0), new(mid, 0, 0, 0, 0, 40, 0), new(length, 0, 0, -50, 0, -60, 0)],
                [new(0, 0, 0, 25, 0, -30, 0), new(mid, 0, 0, 0, 0, 20, 0), new(length, 0, 0, -25, 0, -30, 0)], -0.004), share)));
        }

        MemberCheck Wall(MemberCheckResult r) => r.Checks.Single(c => c.Id == "FLECHA_PAREDE");
        double Total(MemberCheckResult r) => r.Checks.Single(c => c.Id == "FLECHA").Trail.Symbols.Single(s => s.Name == "δ").Value;

        // Peso próprio: −12 e +8 kN·m, abaixo do momento de fissuração (Mr = 1,5·fct,m·Ic/yt = 36 kN·m), seção íntegra:
        // Branson dá EcIc e a flecha imediata é a elástica, 0,4 · 4 = 1,6 mm.
        var masonry = Run(new DeflectionLimit(500));
        Assert.Equal((Total(masonry) - 0.0016) / 0.010, Wall(masonry).Utilization, 6); // 6 m/500 = 12 mm: valem os 10 mm
        // Divisória leve, ℓ/250 e 25 mm: 6 m/250 = 24 mm. Absoluto digitado no critério vale no lugar do da tabela.
        Assert.Equal((Total(masonry) - 0.0016) / 0.024, Wall(Run(new DeflectionLimit(250))).Utilization, 6);
        Assert.Equal((Total(masonry) - 0.0016) / 0.012, Wall(Run(new DeflectionLimit(500, 0.015))).Utilization, 6);
        // Caso de peso próprio com outra carga junto (pode ser a parede), ou fletindo ao contrário: nada é descontado.
        Assert.Equal(Total(masonry) / 0.010, Wall(Run(new DeflectionLimit(500), wallInTheCase: true)).Utilization, 9);
        Assert.Equal(Total(masonry) / 0.010, Wall(Run(new DeflectionLimit(500), share: -0.4)).Utilization, 9);
        // Sem o limite no critério, não há verificação; a flecha total não muda.
        Assert.DoesNotContain(Run(null).Checks, c => c.Id == "FLECHA_PAREDE");
        Assert.Equal(Total(Run(null)), Total(masonry), 12);
        // A viga com carga de um caso de parede diz que o limite vazio não foi verificado; com o limite, ou sem parede, não há nota.
        bool Warned(MemberCheckResult r) => r.Notes.Any(n => n.Id == "PAREDE_SEM_LIMITE");
        Assert.True(Warned(Run(null, line: "G3 Alvenaria")));
        Assert.False(Warned(Run(new DeflectionLimit(500), line: "G3 Alvenaria")));
        Assert.False(Warned(Run(null, line: "G2 Revestimento")));
    }

    [Fact]
    public void Deflection_from_an_analysis_with_the_15_7_3_factor_is_brought_back_to_full_stiffness_before_Branson()
    {
        // A mesma viga com 0,4·EcIc na análise (15.7.3): a flecha do cálculo sai 0,004/0,4 = 10 mm. Branson (17.3.2.1.1)
        // parte da elástica com EcIc integral; sem desfazer o fator, a fissuração contava duas vezes (2,5 vezes a flecha).
        StructuralModel Beam(double factor)
        {
            var model = Model(0.20, 0.50, MemberRole.Beam, 6);
            var old = model.GetMember(1);
            model.RemoveMember(1);
            model.AddMember(new Member(1, old.Start, old.End, old.Section, old.Material) { Design = old.Design, Modifiers = StiffnessModifiers.Bending(factor) });
            model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
            return model;
        }

        MemberCheck Flecha(double factor) => Assert.Single(new ConcreteMemberDesigner().Check(Beam(factor), new WithDeflection(
            [new(0, 0, 0, 50, 0, -60, 0), new(3, 0, 0, 0, 0, 40, 0), new(6, 0, 0, -50, 0, -60, 0)],
            [new(0, 0, 0, 25, 0, -30, 0), new(3, 0, 0, 0, 0, 20, 0), new(6, 0, 0, -25, 0, -30, 0)], -0.004 / factor))).Checks.Single(c => c.Id == "FLECHA");

        Assert.Equal(Flecha(1).Utilization, Flecha(0.4).Utilization, 9);
        Assert.Equal(0.004, Flecha(0.4).Trail.Symbols.Single(x => x.Name == "δel").Value, 12);
    }

    [Fact]
    public void TeeBeamDeflectionUsesTheFlangeInTheSpanAndTheWebAtTheSupports()
    {
        // T 20x60 mesa 80x12, 6 m, C30, mesmos esforços do vão contínuo: no vão a mesa comprimida (TeeStiffness com a As da
        // T), nos apoios a alma (retângulo bw, mesa tracionada), ponderados pela Figura 17.3 (17.3.2.1.1).
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("T 20x60 mesa 80x12", out var tee));
        var model = Model(0.20, 0.60, MemberRole.Beam, 6);
        var old = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, old.Start, old.End, tee!.ToCoreSection(), old.Material) { Design = old.Design });
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        var forces = new WithDeflection([new(0, 0, 0, 50, 0, -60, 0), new(3, 0, 0, 0, 0, 40, 0), new(6, 0, 0, -50, 0, -60, 0)],
            [new(0, 0, 0, 25, 0, -30, 0), new(3, 0, 0, 0, 0, 20, 0), new(6, 0, 0, -25, 0, -30, 0)], -0.004);
        model.Reinforcements = [Saved];
        var over = ConcreteMemberDesigner.DetailBeam(model, 1, forces, new(2, 0.010), new(3, 0.016))!.Result.Bars
            .Where(k => !k.Bottom && k.Start <= 3 && k.End >= 3).Sum(k => Area(k.Quantity, k.Diameter));
        Assert.True(over > 0);
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Checks.Single(c => c.Id == "FLECHA");

        var c = new ConcreteDesignParameters(30);
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var d = 0.60 - edge;
        var ecs = model.GetMember(1).Material.ElasticModulus;
        var neg = BeamDeflection.TeeStiffness(0.8, 0.12, 0.2, 0.6, d, Area(3, 0.016), 30, c, ecs, false);
        var pos = BeamDeflection.TeeStiffness(0.8, 0.12, 0.2, 0.6, d, Area(2, 0.010), 20, c, ecs, true);
        var ei = BeamDeflection.WeightedStiffness(6, neg.EI, 0.9, pos.EI, neg.EI, 0.9);
        var total = 0.004 * ecs * pos.Ic / ei * (1 + BeamDeflection.CreepFactor(1, over / (0.2 * d)));
        Assert.Equal(total / (6 / 250.0), check.Utilization, 9);
    }

    [Fact]
    public void SlenderColumnUsesTheDiagramWithCreepFromTheQuasiPermanentCombination()
    {
        // Pilar 25 × 25 de 7 m (λ = 97), C30, Nd = 600 kN e 40 kN·m nas pontas; na quase permanente 350 kN e 10 kN·m.
        var model = Model(0.25, 0.25, MemberRole.Column, 7);
        var forces = new TwoCombinations([new(0, -600, 0, 0, 0, 40, 0), new(7, -600, 0, 0, 0, 40, 0)],
            [new(0, -350, 0, 0, 0, 10, 0), new(7, -350, 0, 0, 0, 10, 0)]);
        Assert.Equal(CheckStatus.NotChecked, Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Status); // sem a QP marcada
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });

        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, forces));
        var k = Assert.Single(r.Checks);
        Assert.True(double.IsFinite(k.Utilization));
        var c = new ConcreteDesignParameters(30);
        // φ pela Tabela 8.1 (70 %, 2Ac/u = 12,5 cm, 30 dias), Eci do 8.2.8 e ea = θ1·ℓ/2 com θ1 = 1/(100·√ℓ), entre 1/300 e 1/200 (11.3.3.4.2).
        var ea = 7 / (200 * Math.Sqrt(7));
        var phi = ConcreteCreep.Coefficient(30, 70, 12.5, 30);
        var eci = Reacao.Catalogs.Materials.Concrete.FromFck(30).InitialTangentModulus;
        var ecc = ColumnSecondOrder.CreepEccentricity(10, 350, ea, phi, eci, Math.Pow(0.25, 4) / 12, 7);
        var eccZ = ColumnSecondOrder.CreepEccentricity(0, 350, ea, phi, eci, Math.Pow(0.25, 4) / 12, 7);
        var asReq = k.Utilization * 0.04 * 0.0625;
        RectangularColumnSection Section(double a)
        {
            var x = 0.125 - 0.045;
            return new(0.25, 0.25, [new(-x, -x, a / 8), new(x, -x, a / 8), new(x, x, a / 8), new(-x, x, a / 8),
                new(0, -x, a / 8), new(0, x, a / 8), new(-x, 0, a / 8), new(x, 0, a / 8)], c);
        }
        double Utilization(double a)
        {
            var my = ColumnSecondOrder.DesignWithDiagram(Section(a), 7, 600, 40, 40, ecc).MdTotal;
            var mz = ColumnSecondOrder.DesignWithDiagram(Section(a), 7, 600, 0, 0, eccZ).MdTotal;
            return Section(a).Utilization(600, my, mz);
        }
        Assert.True(Utilization(asReq) <= 1.0 + 1e-9);
        Assert.True(Utilization(0.95 * asReq) > 1.0);
        Assert.Equal(phi, k.Trail.Symbols.Single(x => x.Name == "φ").Value, 9);
        Assert.Equal(ecc, k.Trail.Symbols.Single(x => x.Name == "ecc,y").Value, 9);
    }

    /// <summary>
    /// Com λ &gt; 90 o momento total depende das barras (15.8.3.3.4): o exibido é o das adotadas, e com ele a conta à mão repete o aproveitamento.
    /// </summary>
    [Theory]
    [InlineData(4, 0.020)]
    [InlineData(4, 0.025)]
    public void SlenderColumnShowsTheMomentOfTheAdoptedBars(int count, double phi)
    {
        var model = Model(0.25, 0.25, MemberRole.Column, 7);
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new(count, phi) }];
        var forces = new TwoCombinations([new(0, -600, 0, 0, 0, 20, 0), new(7, -600, 0, 0, 0, 20, 0)],
            [new(0, -350, 0, 0, 0, 10, 0), new(7, -350, 0, 0, 0, 10, 0)]);
        var k = Assert.Single(new ConcreteMemberDesigner().Check(model, forces)).Checks.Single(x => x.Id == "FLEXO_COMPRESSAO");
        double Get(string name) => k.Trail.Symbols.Single(x => x.Name == name).Value;

        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces, new(count, phi))!;
        ReinforcingBar[] bars = [.. detail.Positions.Select(p => new ReinforcingBar(p.Y - 0.125, p.Z - 0.125, detail.Bars.Area / count))];
        var section = new RectangularColumnSection(0.25, 0.25, bars, new ConcreteDesignParameters(30));
        Assert.Equal(ColumnSecondOrder.DesignWithDiagram(section, 7, 600, 20, 20, Get("ecc,y")).MdTotal, Get("Md,tot,y"), 6);
        Assert.Equal(k.Utilization, section.Utilization(600, Get("Md,tot,y"), Get("Md,tot,z")), 6);
    }

    /// <summary>
    /// Concreto criado fora do catálogo: com o tipo de concreto, a classe vale em qualquer palavra do nome e dá o mesmo
    /// resultado do C30 do catálogo; sem classe no nome, a barra fica não verificada com a mensagem de como corrigir.
    /// </summary>
    [Fact]
    public void Concreto_fora_do_catalogo_pela_classe_no_nome()
    {
        var forces = new Forces([new(0, 0, 0, 150, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -150, 0, 0, 0)]);
        var reference = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), forces));
        StructuralModel Renamed(string name, double? fck = null, string? grade = null)
        {
            var model = new StructuralModel();
            var mat = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial() with { Name = name, Kind = MaterialKind.CastInPlaceConcrete, Fck = fck, Grade = grade };
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 5, 0, 0), new RectangleSection(0.20, 0.50).ToCoreSection(), mat)
            {
                Design = new MemberDesign { Role = MemberRole.Beam },
            });
            return model;
        }

        var named = Assert.Single(new ConcreteMemberDesigner().Check(Renamed("Concreto usinado C30"), forces));
        Assert.Equal(reference.Checks.Single(k => k.Id == "FLEXAO").Utilization, named.Checks.Single(k => k.Id == "FLEXAO").Utilization, 12);

        var nameless = Assert.Single(new ConcreteMemberDesigner().Check(Renamed("Concreto da obra"), forces));
        Assert.Equal(CheckStatus.NotChecked, nameless.Status);
        Assert.Contains("Concreto C30", Assert.Single(nameless.Notes, n => n.Id == "CONCRETO_SEM_FCK").Message, StringComparison.Ordinal);

        // Formato 48: o f_ck ou a classe dos dados do material vêm antes do nome; se discordam do nome, vale o dado, com aviso.
        foreach (var (name, fck, grade, diverges) in new[] { ("Concreto da obra", (double?)30e3, (string?)null, false), ("Concreto da obra", null, "C30", false), ("Concreto C25", 30e3, null, true) })
        {
            var r = Assert.Single(new ConcreteMemberDesigner().Check(Renamed(name, fck, grade), forces));
            Assert.Equal(reference.Checks.Single(k => k.Id == "FLEXAO").Utilization, r.Checks.Single(k => k.Id == "FLEXAO").Utilization, 12);
            Assert.Equal(diverges, r.Notes.Any(n => n.Id == "CONCRETO_CLASSE_DIVERGE"));
        }
    }

    [Fact]
    public void SteelMembersAndOtherSectionsAreNotChecked()
    {
        var forces = new Forces([new(0, 0, 0, 10, 0, 10, 0)]);
        var steel = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.2, 0.5, MemberRole.Beam, material: "S"), forces));
        Assert.Equal(CheckStatus.NotChecked, steel.Status);
        Assert.False(ConcreteMemberDesigner.IsConcrete(SteelGrades.A572Grade50.ToCoreMaterial()));
        Assert.True(ConcreteMemberDesigner.IsConcrete(Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial()));
    }

    private sealed class Frequent(SectionForces[] ultimate, SectionForces[] frequent) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("FREQ", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? ultimate : frequent;
    }

    [Fact]
    public void BeamCrackWidthIsCheckedOnTheFrequentCombinationAndMissingServiceIsPending()
    {
        // Viga 20 × 50, C30, CAA II (wk,lim = 0,3 mm, Tabela 13.4): ELU +120 kN·m no meio, frequente +70 kN·m. Conta de
        // 17.3.3.2 à mão: As das barras da BarChoice para a As do ELU, σs no estádio II e Acr até 7,5φ do eixo.
        var model = Model(0.20, 0.50, MemberRole.Beam);
        model.AddCombination(new LoadCombination("FREQ", []) { Kind = CombinationKind.ServiceFrequent });
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model,
            new Frequent([new(0, 0, 0, 90, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -90, 0, 0, 0)], [new(2.5, 0, 0, 0, 0, 70, 0)])));
        var check = r.Checks.Single(k => k.Id == "FISSURACAO");
        var c = new ConcreteDesignParameters(30);
        var steel = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 120, c).As;
        var bars = Reacao.Codes.Concrete.Detailing.BarChoice.ForArea(steel, 0.20, 0.03, 0.005, 0.019);
        var (phi, area) = (bars.Diameter, bars.Area);
        var sigma = BeamCracking.SteelStress(0.20, 0.465 - phi / 2, area, 70);
        var wk = BeamCracking.Width(phi, sigma, area / (0.20 * Math.Min(0.035 + 8 * phi, 0.25)), c).Wk;
        Assert.Equal(wk / 0.3e-3, check.Utilization, 9);
        // Sem a quase permanente, a flecha fica como pendência declarada (atende com pendência), nunca some.
        Assert.Contains(r.Pending(), n => n.Id == "SEM_SERVICO" && n.Message.Contains("flecha"));
    }

    [Fact]
    public void MissingServiceWithHandWrittenCombinationsSaysTheyDoNotCount()
    {
        // Projeto só com combinações escritas à mão ("SERV ..." sem tipo): a flecha fica pendente e a nota diz por quê.
        var model = Model(0.20, 0.50, MemberRole.Beam);
        model.AddCombination(new LoadCombination("SERV G+Q", []));
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model,
            new Frequent([new(0, 0, 0, 90, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -90, 0, 0, 0)], [])));
        Assert.Contains(r.Pending(), n => n.Id == "SEM_SERVICO" && n.Message.Contains("flecha") && n.Message.Contains("escritas à mão"));
        Assert.DoesNotContain(r.Checks, k => k.Id == "FLECHA");
    }

    private sealed class TwoFrequent(SectionForces[] ultimate, SectionForces[] first, SectionForces[] second) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("FREQ 1", false), new("FREQ 2", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            combination == "ELU" ? ultimate : combination == "FREQ 1" ? first : second;
    }

    [Fact]
    public void Beam_crack_width_takes_the_worst_of_all_frequent_combinations_whatever_the_order()
    {
        // Mesma viga do caso anterior com duas frequentes: 50 kN·m (sem vento) e 70 kN·m (com vento, 0,3·ψ1). A NBR 6118
        // (11.8.3.1) verifica todas as combinações; antes só a primeira da lista entrava. Trocando a ordem, o wk não muda.
        MemberCheck Crack(string firstName)
        {
            var model = Model(0.20, 0.50, MemberRole.Beam);
            foreach (var name in firstName == "FREQ 1" ? new[] { "FREQ 1", "FREQ 2" } : ["FREQ 2", "FREQ 1"])
                model.AddCombination(new LoadCombination(name, []) { Kind = CombinationKind.ServiceFrequent });
            var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new TwoFrequent([new(0, 0, 0, 90, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0),
                new(5, 0, 0, -90, 0, 0, 0)], [new(2.5, 0, 0, 0, 0, 50, 0)], [new(2.5, 0, 0, 0, 0, 70, 0)])));
            return r.Checks.Single(k => k.Id == "FISSURACAO");
        }

        var (a, b) = (Crack("FREQ 1"), Crack("FREQ 2"));
        Assert.Equal("FREQ 2", a.Combination);
        Assert.Equal(a.Utilization, b.Utilization, 12);
        Assert.Equal(70, a.Trail.Symbols.Single(x => x.Name == "Mfreq").Value, 9);
    }

    [Fact]
    public void Crack_width_takes_the_saved_bars_at_the_centre_of_their_layers()
    {
        // 14 × 50, C30, gravada com 6 φ 16 embaixo em três camadas de duas, passo de 16 + 22,8 mm (1,2·dmáx), cobrimento de 3 cm e estribo φ 5:
        // centro a 8,18 cm da face e a última camada a 12,06 cm. Conta de 17.3.3.2 à mão (NBR 6118:2023), σs no estádio II e Acr até 7,5φ dela.
        var model = Model(0.14, 0.50, MemberRole.Beam);
        model.AddCombination(new LoadCombination("FREQ", []) { Kind = CombinationKind.ServiceFrequent });
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(6, 0.016), Top = new BarSet(2, 0.010), Stirrups = new StirrupSet(0.005, 0.10) }];
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model,
            new Frequent([new(0, 0, 0, 90, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -90, 0, 0, 0)], [new(2.5, 0, 0, 0, 0, 90, 0)]))).Checks.Single(k => k.Id == "FISSURACAO");
        var area = 6 * Math.PI * 0.016 * 0.016 / 4;
        var sigma = BeamCracking.SteelStress(0.14, 0.50 - 0.0818, area, 90);
        Assert.Equal(sigma, check.Trail.Symbols.Single(x => x.Name == "σs").Value, 6);
        Assert.Equal(BeamCracking.Width(0.016, sigma, area / (0.14 * (0.1206 + 7.5 * 0.016)), new ConcreteDesignParameters(30)).Wk / 0.3e-3, check.Utilization, 9);
    }

    [Theory]
    [InlineData(40, 100)] // M > N·(d − h/2): flexão em torno das barras mais a tração inteira nelas.
    [InlineData(10, 150)] // Tração entre as duas armaduras: cada face leva N/2 e o binário do momento.
    public void Crack_width_counts_the_tension_of_the_beam(double moment, double tension)
    {
        // NBR 6118:2023, 17.3.3.2: σs no estádio II da seção com momento e tração, pelo equilíbrio nas barras de 3 φ 16 a 4,3 cm da face.
        var model = Model(0.20, 0.50, MemberRole.Beam);
        model.AddCombination(new LoadCombination("FREQ", []) { Kind = CombinationKind.ServiceFrequent });
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(3, 0.016), Top = new BarSet(3, 0.016), Stirrups = new StirrupSet(0.005, 0.10) }];
        var check = Assert.Single(new ConcreteMemberDesigner().Check(model, new Frequent(
            [new(0, 100, 0, 50, 0, 0, 0), new(2.5, 100, 0, 0, 0, 60, 0), new(5, 100, 0, -50, 0, 0, 0)], [new(2.5, tension, 0, 0, 0, moment, 0)]))).Checks.Single(k => k.Id == "FISSURACAO");
        var (d, area) = (0.457, 3 * Math.PI * 0.016 * 0.016 / 4);
        var arm = d - 0.25;
        var sigma = moment > tension * arm ? BeamCracking.SteelStress(0.20, d, area, moment - tension * arm) + tension / area : (tension / 2 + moment / (2 * arm)) / area;
        Assert.Equal(sigma, check.Trail.Symbols.Single(x => x.Name == "σs").Value, 6);
        Assert.True(sigma > 1.2 * BeamCracking.SteelStress(0.20, d, area, moment));
    }

    [Fact]
    public void BeamCrackWidthJustOverTheLimitRaisesTheBarsInsteadOfFailing()
    {
        // Viga 20 × 50, C30, ELU 150 kN·m, frequente 120 kN·m, limite de 0,2 mm (CAA III e IV, Tabela 13.4): as barras da
        // As do ELU (3 φ 20) dão wk ≈ 0,23 mm. CrackBars acha a menor armadura das bitolas que fecha, como o projetista faria
        // (desce a bitola ou aumenta a área); a verificação e o detalhamento usam essas barras e só reprovam sem nenhuma.
        var c = new ConcreteDesignParameters(30);
        var criteria = ConcreteCriteria.Default;
        var steel = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 150, c).As;
        var first = Reacao.Codes.Concrete.Detailing.BarChoice.ForArea(steel, 0.20, 0.03, 0.005, 0.019);
        // Cobrimento de 3 cm, estribo φ 5 e camadas a φ + 22,8 mm (1,2·dmáx) uma da outra, as de fora cheias.
        double Wk(Reacao.Codes.Concrete.Detailing.ChosenBars b)
        {
            var (phi, perLayer) = (b.Diameter, (int)((0.13 + 0.0228) / (b.Diameter + Math.Max(0.0228, b.Diameter)) + 1e-9));
            var layers = Enumerable.Range(0, b.Count).Select(i => 0.035 + phi / 2 + i / perLayer * (phi + 0.0228)).ToList();
            return BeamCracking.Width(phi, BeamCracking.SteelStress(0.20, 0.50 - layers.Average(), b.Area, 120), b.Area / (0.20 * Math.Min(layers.Max() + 7.5 * phi, 0.25)), c).Wk;
        }

        var place = new ConcreteMemberDesigner.BarPlace(0.03, 0.005, 0, 0.019, 0);
        Assert.True(Wk(first) > 0.2e-3);
        var raised = ConcreteMemberDesigner.CrackBars(steel, 120, 0, 0.20, 0.20, 0.50, place, criteria, c, 0.2e-3)!;
        Assert.True(Wk(raised) <= 0.2e-3);
        Assert.True(raised.Area >= steel && raised != first); // pode ser menos área que 3 φ 20 com bitola menor
        // Nenhuma combinação de menos área das bitolas do critério fecha (até 2 camadas).
        Assert.DoesNotContain(criteria.BarDiameters.SelectMany(phi => Enumerable.Range(2, 12).Select(n => new Reacao.Codes.Concrete.Detailing.ChosenBars(n, phi, 1))),
            b => b.Area >= steel && b.Area < raised.Area - 1e-12 && Wk(b) <= 0.2e-3
                && Reacao.Codes.Concrete.Detailing.BarChoice.ForArea(b.Area * (1 - 1e-9), 0.20, 0.03, 0.005, 0.019, [b.Diameter]).Layers <= 2);
        Assert.Null(ConcreteMemberDesigner.CrackBars(steel, 120, 0, 0.20, 0.20, 0.50, place, criteria, c, 0.02e-3));
    }

    [Fact]
    public void WallColumnChecksTheMostCompressedStripWithLocalizedSecondOrder()
    {
        // Pilar-parede 120 × 20 (b = 1,20 em y ≥ 5·0,20), C30, 3 m: Nd = 2400 kN, Mz = 300 kN·m no plano, My = 20 kN·m fora.
        // 15.9.3: faixas de até 3t = 0,60 m → 2 faixas; a de x = +0,30: Ni = (2400/1,2 + 12·300·0,30/1,2³)·0,60 = 1575 kN,
        // M1d fora do plano = 20·0,60/1,20 = 10 kN·m < M1d,mín = 1575·(0,015 + 0,03·0,20) = 33,075 kN·m; λ = 3·√12/0,20 = 52.
        // Curvatura aproximada: ν = 1575/(0,60·0,20·30000/1,4) = 0,6125, 1/r = 0,005/(0,20·1,1125),
        // Md,tot = 33,075 + 1575·3²/10·0,02247 = 64,93 kN·m.
        var forces = new Forces([new(0, -2400, 0, 0, 0, 20, 300), new(3, -2400, 0, 0, 0, 20, 300)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(1.20, 0.20, MemberRole.Column, 3), forces));
        var wall = r.Checks.Single(k => k.Id == "PILAR_PAREDE");
        double Get(string n) => wall.Trail.Symbols.Single(x => x.Name == n).Value;
        Assert.Equal(2, Get("faixas"));
        Assert.Equal(1575, Get("Nd,i"), 9);
        Assert.Equal(33.075, Get("M1d,i"), 9);
        var nu = 1575 / (0.6 * 0.2 * 30000 / 1.4);
        Assert.Equal(33.075 + 1575 * 9 / 10.0 * 0.005 / (0.2 * (nu + 0.5)), Get("Md,tot,i"), 9);
        Assert.InRange(Get("Md,tot,i"), 64.9, 65.0);
        // Curvatura reversa com ±80 kN·m fora do plano (±40 na faixa, acima do mínimo): αb = 0,4 daria 47,8 kN·m, mas a envoltória
        // mínima com 2ª ordem (15.3.2) mantém os 64,93 do momento mínimo nas duas pontas.
        var reversed = new Forces([new(0, -2400, 0, 0, 0, 80, 300), new(3, -2400, 0, 0, 0, -80, 300)]);
        Assert.Equal(Get("Md,tot,i"), new ConcreteMemberDesigner().Check(Model(1.20, 0.20, MemberRole.Column, 3), reversed).Single().Checks
            .Single(k => k.Id == "PILAR_PAREDE").Trail.Symbols.Single(x => x.Name == "Md,tot,i").Value, 9);
        // Sem momento no plano vale o mínimo (11.3.3.4.3): 2400·(0,015 + 0,03·1,20) = 122,4 kN·m, e a faixa de x = 0,30 leva
        // (2400/1,2 + 12·122,4·0,30/1,2³)·0,60 = 1353 kN em vez de 1200.
        var centered = new Forces([new(0, -2400, 0, 0, 0, 20, 0), new(3, -2400, 0, 0, 0, 20, 0)]);
        Assert.Equal(1353, new ConcreteMemberDesigner().Check(Model(1.20, 0.20, MemberRole.Column, 3), centered).Single().Checks
            .Single(k => k.Id == "PILAR_PAREDE").Trail.Symbols.Single(x => x.Name == "Nd,i").Value, 9);
        // Momento fora do plano só no meio do lance (100 kN·m, 50 na faixa): αb = 1 (15.8.2 b) e soma-se à 2ª ordem inteira, 50 + 31,86.
        var middle = new Forces([new(0, -2400, 0, 0, 0, 0, 300), new(1.5, -2400, 0, 0, 0, 100, 300), new(3, -2400, 0, 0, 0, 0, 300)]);
        Assert.Equal(50 + 1575 * 9 / 10.0 * 0.005 / (0.2 * (nu + 0.5)), new ConcreteMemberDesigner().Check(Model(1.20, 0.20, MemberRole.Column, 3), middle).Single().Checks
            .Single(k => k.Id == "PILAR_PAREDE").Trail.Symbols.Single(x => x.Name == "Md,tot,i").Value, 9);
        // A faixa fica no limite com a armadura achada (8 barras iguais na seção 0,60 × 0,20).
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var a = Get("As,faixa") * 1e-4;
        Assert.Equal(1, wall.Utilization, 2); // a armadura da faixa vem do equilíbrio: esforço ≈ resistência
        RectangularColumnSection Strip(double total)
        {
            var (x, y) = (0.30 - edge, 0.10 - edge);
            return new(0.60, 0.20, [new(-x, -y, total / 8), new(x, -y, total / 8), new(x, y, total / 8), new(-x, y, total / 8),
                new(0, -y, total / 8), new(0, y, total / 8), new(-x, 0, total / 8), new(x, 0, total / 8)], new ConcreteDesignParameters(30));
        }
        Assert.True(Strip(a).Utilization(1575, Get("Md,tot,i"), 0) <= 1 + 1e-9);
        Assert.True(Strip(0.9 * a).Utilization(1575, Get("Md,tot,i"), 0) > 1);

        // Detalhamento: a As da faixa por metro vale para a lâmina inteira (a ponta mais comprimida troca com o vento), mais
        // que a da seção com 8 barras; o automático cobre essa As e a gravada abaixo dela não atende.
        var model = Model(1.20, 0.20, MemberRole.Column, 3);
        var whole = Get("As,faixa/m") * 1e-4 * 1.20;
        Assert.True(whole > r.Checks.Single(k => k.Id == "FLEXO_COMPRESSAO").Trail.Symbols.Single(x => x.Name == "As").Value * 1e-4);
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        Assert.True(detail.Bars.Area >= whole - 1e-12);
        Assert.Equal(whole, detail.RequiredArea, 12);
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(8, 0.020) }];
        var adopted = new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single(k => k.Id == "ARMADURA_ADOTADA");
        Assert.Equal(whole / (8 * Math.PI * 0.02 * 0.02 / 4), adopted.Utilization, 9);

        // Pilar comum (lados 30 × 30) não ganha a verificação; lâmina com λ ≥ 90 é recusada.
        Assert.DoesNotContain(new ConcreteMemberDesigner().Check(Model(0.30, 0.30, MemberRole.Column, 3), forces).Single().Checks, k => k.Id == "PILAR_PAREDE");
        var qp = new TwoCombinations([new(0, -2400, 0, 0, 0, 20, 300), new(5.5, -2400, 0, 0, 0, 20, 300)],
            [new(0, -1200, 0, 0, 0, 10, 150), new(5.5, -1200, 0, 0, 0, 10, 150)]);
        var slenderModel = Model(1.20, 0.20, MemberRole.Column, 5.5);
        slenderModel.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        var slender = new ConcreteMemberDesigner().Check(slenderModel, qp).Single();
        Assert.Equal(CheckStatus.NotChecked, slender.Status);
        Assert.Contains(slender.Notes, n => n.Id == "PILAR_PAREDE_ESBELTO");
    }

    [Fact]
    public void ColumnChecksShearAndThinColumnIsAmplifiedByGammaN()
    {
        // Pilar 15 × 40, C30, 3 m: γn = 1,95 − 0,05·15 = 1,20 (Tabela 13.1). Vz = 40 kN com bw = 0,15 e d = 0,40 − c − 1,5 cm.
        var model = Model(0.15, 0.40, MemberRole.Column, 3);
        var forces = new Forces([new(0, -300, 0, 40, 0, 20, 0), new(3, -300, 0, 40, 0, -20, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, forces));
        Assert.Contains(r.Notes, n => n.Id == "GAMA_N" && n.Message.Contains("1,20"));
        var shear = r.Checks.Single(k => k.Id == "CORTANTE");
        var edge = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var expected = BeamShear.ModelI(0.15, 0.40 - edge, 1.2 * 40, new ConcreteDesignParameters(30));
        Assert.Equal(1.2 * 40 / expected.VRd2, shear.Utilization, 9);
        Assert.Equal(1.2 * 300, r.Checks.Single(k => k.Id == "FLEXO_COMPRESSAO").Trail.Symbols.Single(x => x.Name == "Nd").Value, 9);
        Assert.Equal(1.2, r.Checks.Single(k => k.Id == "FLEXO_COMPRESSAO").Trail.Symbols.Single(x => x.Name == "γn").Value, 9);
    }

    [Fact]
    public void ColumnBelowTheMinimumAreaFailsAndGetsTheSmallestSectionThatPasses()
    {
        // NBR 6118:2023, 13.2.3: Ac ≥ 360 cm² com qualquer lado. 14 × 20 tem 280 cm²: 360/280 = 1,286.
        var forces = new Forces([new(0, -60, 0, 0, 0, 0, 0), new(2.8, -60, 0, 0, 0, 0, 0)]);
        MemberCheckResult Check(double b, double h) => Model(b, h, MemberRole.Column, 2.8) is var m
            ? ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single() : null!;
        var r = Check(0.14, 0.20);
        Assert.Equal(CheckStatus.Fails, r.Status);
        Assert.Equal(360.0 / 280, r.Checks.Single(k => k.Id == "AREA_MINIMA_PILAR").Utilization, 9);
        // De 5 em 5 cm com pelo menos 360 cm²: 15 × 25 (375), 20 × 20 (400), 14 × 30 (420).
        var note = r.Notes.Single(n => n.Id == "PILAR_SECAO_MINIMA").Message;
        Assert.Contains("15 × 25 cm", note);
        Assert.Contains("14 × 30 cm", note);
        Assert.Contains("20 × 20 cm", note);
        Assert.Equal(CheckStatus.Ok, Check(0.15, 0.25).Status);
        Assert.DoesNotContain(Check(0.14, 0.26).Checks, k => k.Id == "AREA_MINIMA_PILAR");
    }

    [Theory]
    [InlineData(0.15, 0.30, -500, 12)]
    [InlineData(0.20, 0.20, -1100, 20)]
    public void TheSuggestedColumnSectionIsTheSmallestOfTheGridThatPasses(double b, double h, double n, double my)
    {
        var forces = new Forces([new(0, n, 0, 0, 0, my, 0), new(2.8, n, 0, 0, 0, -my, 0)]);
        MemberCheckResult Check(double y, double z) => Model(y, z, MemberRole.Column, 2.8) is var m
            ? ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single() : null!;
        var note = Check(b, h).Notes.Single(x => x.Id == "PILAR_SECAO_MINIMA").Message;
        // Força bruta: todas as seções da malha, e a de menor área que atende.
        var passing = (from y in Enumerable.Range(3, 10).Select(i => i * 0.05) from z in Enumerable.Range(3, 10).Select(i => i * 0.05)
            where y >= b - 1e-9 && z >= h - 1e-9 && Math.Max(y, z) < 5 * Math.Min(y, z) - 1e-9 && Check(y, z).Status == CheckStatus.Ok
            select (y, z)).ToList();
        var area = passing.Min(x => x.y * x.z);
        Assert.Contains(passing.Where(x => x.y * x.z <= area + 1e-9), x => note.Contains($"(estimado): {100 * Math.Min(x.y, x.z):0} × {100 * Math.Max(x.y, x.z):0} cm"));
        // A seção que passa não leva a nota.
        Assert.DoesNotContain(Check(passing[^1].y, passing[^1].z).Notes, x => x.Id == "PILAR_SECAO_MINIMA");
    }

    [Theory]
    [InlineData(0.15, 0.35)]
    [InlineData(0.20, 0.30)]
    [InlineData(0.20, 0.45)]
    public void LargerColumnAttractsTheMomentOfTheClosedSolution(double b, double h)
    {
        // Um nó só (processo de Cross; Süssekind, Curso de Análise Estrutural, v. 3): viga de 5 m engastada na outra ponta, q = 20 kN/m, M = q·ℓ²/12,
        // que se reparte por 4EI/L entre a viga e o pilar; metade do momento do pilar vai ao pé engastado, com o sinal trocado no diagrama.
        StructuralModel Frame(double y, double z)
        {
            var m = Model(y, z, MemberRole.Column, 3);
            m.AddNode(3, 5, 0, 3);
            m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), new RectangleSection(0.15, 0.40).ToCoreSection(), m.Members.First().Material) { Modifiers = StiffnessModifiers.Bending(0.4) });
            m.AddSupport(Support.Fixed(m.GetNode(1)));
            m.AddSupport(Support.Fixed(m.GetNode(3)));
            return m;
        }

        double Top(double y, double z)
        {
            var (column, beam) = (Frame(y, z).GetMember(1).Section, 0.4 * 0.15 * Math.Pow(0.40, 3) / 12 / 5);
            var k = (Math.Abs(Frame(y, z).GetMember(1).LocalAxes()[1, 1]) > 0.999 ? column.InertiaY : column.InertiaZ) / 3;
            return 20 * 25 / 12.0 * k / (k + beam);
        }

        var model = Frame(0.15, 0.30);
        var aboutY = Math.Abs(model.GetMember(1).LocalAxes()[1, 1]) > 0.999;
        SectionForces At(double x, double m, double v) => new(x, -300, aboutY ? 0 : v, aboutY ? v : 0, 0, aboutY ? m : 0, aboutY ? 0 : m);
        var now = Top(0.15, 0.30);
        var grown = new StifferColumnForces(model, model.GetMember(1), new RectangleSection(b, h).ToCoreSection(),
            new Forces([At(0, -now / 2, now / 2), At(1.5, now / 4, now / 2), At(3, now, now / 2)])).Stations(1, "ELU");
        var then = Top(b, h);
        double Moment(SectionForces f) => aboutY ? f.My : f.Mz;
        Assert.Equal(-then / 2, Moment(grown[0]), 9);
        Assert.Equal(then / 4, Moment(grown[1]), 9);
        Assert.Equal(then, Moment(grown[2]), 9);
        Assert.Equal(then / 2, aboutY ? grown[2].Vz : grown[2].Vy, 9);
        Assert.Equal(-300, grown[2].N);
    }

    [Fact]
    public void SavedBarsThatFailInASectionThatPassesAreNamedAsTheProblem()
    {
        var forces = new Forces([new(0, -900, 0, 0, 0, 30, 0), new(2.8, -900, 0, 0, 0, -30, 0)]);
        var m = Model(0.20, 0.40, MemberRole.Column, 2.8);
        m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(4, 0.010) }];
        var r = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single();
        Assert.Contains("barras gravadas", r.Notes.Single(x => x.Id == "PILAR_SECAO_MINIMA").Message);
    }

    [Theory]
    // Pilar 20 × 40, C30, Nd = 600 kN, com cortante na direção de 20 cm (bw = 0,40 e d = 0,20 − 0,045 = 0,155 m). NBR 6118:2023, 18.4.3 com 18.3.3.2:
    // Vc = 0,6·fctd·bw·d = 0,6·1448·0,40·0,155 = 53,9 kN. Acima dele, s ≤ 0,6·d = 9,3 cm; abaixo valem só os limites do pilar.
    [InlineData(40, false)]
    [InlineData(80, true)]
    public void Column_stirrups_follow_the_beam_spacing_where_shear_needs_them(double v, bool closer)
    {
        var model = Model(0.20, 0.40, MemberRole.Column, 3);
        var forces = new Forces([new(0, -600, v, 0, 0, 0, v * 0.2), new(3, -600, v, 0, 0, 0, -v * 0.2)]);
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        var check = detail.Checks.SingleOrDefault(c => c.Id == "ESPACAMENTO_ESTRIBO_CORTANTE");
        Assert.Equal(closer, check is not null);
        if (check is null)
        {
            Assert.True(detail.Stirrups.Spacing > 0.093);
            return;
        }

        Assert.Equal(0.6 * 0.155, check.Required, 9);
        // A mínima por ramo (17.4.1.1.1), 0,2·fctm/fywk·bw/2 = 2,32 cm²/m, pede φ5 c/8, mais leve que φ6,3 c/9.
        Assert.Equal((0.005, 0.08), (detail.Stirrups.Diameter, detail.Stirrups.Spacing));
        // O gravado mais aberto reprova.
        var saved = ConcreteMemberDesigner.DetailColumn(model, 1, forces, detail.Bars, detail.Stirrups with { Spacing = 0.12 })!;
        Assert.False(saved.Checks.Single(c => c.Id == "ESPACAMENTO_ESTRIBO_CORTANTE").Ok);
    }

    [Fact]
    public void Continuous_beam_matches_a_hand_calculation_step_by_step()
    {
        // Viga contínua de dois vãos iguais de 6 m, 20 × 50, C30, CA-50, CAA II, carga de 20 kN/m mais o peso próprio.
        // Conta à mão independente, sem as rotinas do programa:
        // 1) Esforços da viga contínua de dois vãos iguais com carga uniforme (Martha, Análise de Estruturas, 2. ed.):
        //    reação extrema 3qL/8, momento no apoio interno −qL²/8, cortante junto a ele 5qL/8.
        const double L = 6;
        var qd = 1.4 * (20 + 25 * 0.20 * 0.50); // γf = 1,4 (11.7.1): 31,5 kN/m
        var stations = Enumerable.Range(0, 13).Select(i => 0.5 * i)
            .Select(x => new SectionForces(x, 0, 0, 3 * qd * L / 8 - qd * x, 0, 3 * qd * L * x / 8 - qd * x * x / 2, 0)).ToArray();
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam, L), new Forces(stations)));

        // 2) Flexão no apoio interno (17.2.2, bloco retangular 0,8x com 0,85·fcd; fck ≤ 50 MPa): d = 50 − 3 − 0,5 − 1 = 45,5 cm.
        const double b = 0.20, d = 0.455, fcd = 30_000 / 1.4, fyd = 500_000 / 1.15;
        var md = qd * L * L / 8; // 141,75 kN·m
        // 0,68·b·fcd·x·(d − 0,4x) = Md → 0,272·b·fcd·x² − 0,68·b·fcd·d·x + Md = 0, menor raiz.
        double a2 = 0.272 * b * fcd, a1 = -0.68 * b * fcd * d;
        var x = (-a1 - Math.Sqrt(a1 * a1 - 4 * a2 * md)) / (2 * a2);
        Assert.True(x / d <= 0.45); // 14.6.4.3: dutilidade sem armadura de compressão
        var asHand = Math.Max(md / (fyd * (d - 0.4 * x)), 0.0015 * b * 0.50); // ρmín = 0,150 % (Tabela 17.3)
        var flexure = r.Checks.Single(k => k.Id == "FLEXAO");
        Assert.Equal(md, flexure.Trail.Symbols.Single(s => s.Name == "Md").Value, 6);
        Assert.Equal(asHand * 1e4, flexure.Trail.Symbols.Single(s => s.Name == "As").Value, 3);

        // 3) Cortante junto ao apoio interno (17.4.2.2, modelo I): VRd2 = 0,27·αv2·fcd·b·d; Vc = Vc0 = 0,6·fctd·b·d;
        //    Asw/s = (VSd − Vc)/(0,9·d·fywd), no mínimo 0,2·fctm/fywk·b (17.4.1.1.1).
        var vd = 5 * qd * L / 8;
        var vrd2 = 0.27 * (1 - 30 / 250.0) * fcd * b * d;
        var fctm = 0.3 * Math.Pow(30, 2.0 / 3) * 1000;
        var vc = 0.6 * (0.7 * fctm / 1.4) * b * d;
        var asw = Math.Max((vd - vc) / (0.9 * d * fyd), 0.2 * fctm / 500_000 * b);
        var shear = r.Checks.Single(k => k.Id == "CORTANTE");
        Assert.Equal(vd / vrd2, shear.Utilization, 6);
        Assert.Equal(asw * 1e4, shear.Trail.Symbols.Single(s => s.Name == "Asw/s").Value, 3);
    }
}
