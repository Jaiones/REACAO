using System.Text.Json.Nodes;
using Reacao.Codes.Imperfections;
using Reacao.Codes.Memorial;
using Reacao.Codes.Nbr;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Arquivo <c>.reacao</c> versão 2, importação de cargas por CSV, imperfeições globais, dados da NBR 6120 e dados do
/// memorial. Unidades kN e m. Os valores esperados vêm da estática do próprio exemplo (equilíbrio de um pórtico e
/// de uma viga biapoiada), calculados à mão nos comentários.
/// </summary>
public class LoadsAndFileTests
{
    /// <summary>Pórtico plano de um vão: pilares de 4 m, viga de 6 m, engastado nas bases.</summary>
    private static (StructuralModel Model, Member Beam, LoadCase Dead, LoadCase Live, LoadCase Wind) Portal()
    {
        var steel = new Material("aço", 200e6, 77.0);
        var section = Section.Plane("perfil", 0.01, 2e-4);
        var model = StructuralModel.Plane();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 4);
        var n3 = model.AddNode(3, 6, 0, 4);
        var n4 = model.AddNode(4, 6, 0, 0);
        model.AddMember(new Member(1, n1, n2, section, steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, steel));
        model.AddMember(new Member(3, n4, n3, section, steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var dead = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        dead.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10.0));
        var live = model.AddLoadCase(new LoadCase("SC") { Nature = LoadNature.Variable });
        live.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -5.0));
        live.Add(new NodalLoad(n2, Fz: -20.0));
        var wind = model.AddLoadCase(new LoadCase("V") { Nature = LoadNature.Wind });
        wind.Add(new NodalLoad(n2, Fx: 12.0));
        model.Criteria = new ProjectCriteria { Code = Nbr8681.Edition2025.Id, Level = CriteriaLevel.Basic };
        model.Criteria.Options[Nbr8681.OptionKeys.Structure] = "metalica";
        model.Criteria.Options[Nbr8681.OptionKeys.Use] = "uso-sem-predominancia";
        return (model, beam, dead, live, wind);
    }

    /// <summary>
    /// Imperfeição global: a soma das reações horizontais do caso de imperfeição é a inclinação vezes a soma das
    /// reações verticais do caso de origem. À mão, para o caso PP: peso próprio 77 × 0,01 × (4 + 6 + 4) = 10,78 kN
    /// mais 10 × 6 = 60 kN → 70,78 kN; com inclinação 0,003, força horizontal total 0,21234 kN.
    /// </summary>
    [Fact]
    public void NotionalLoadsFollowGravityLoads()
    {
        var (model, _, dead, live, wind) = Portal();
        const double angle = 0.003;
        var results = NotionalLoads.CreateForGravityCases(model, angle);
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Empty(r.Notes));
        Assert.DoesNotContain(results, r => ReferenceEquals(r.Case.Imperfection!.Source, wind));

        foreach (var (source, vertical) in new[] { (dead, 70.78), (live, 50.0) })
        {
            var imperfection = results.Single(r => ReferenceEquals(r.Case.Imperfection!.Source, source)).Case;
            var gravity = LinearStaticAnalysis.Run(model, source);
            var notional = LinearStaticAnalysis.Run(model, imperfection);
            Assert.Equal(vertical, gravity.Reactions.Sum(r => r.Fz), 9);
            Assert.Equal(-angle * vertical, notional.Reactions.Sum(r => r.Fx), 9);
            Assert.Equal(0.0, notional.Reactions.Sum(r => r.Fz), 9);
        }

        // Gerar de novo não duplica; modelo plano não aceita a direção Y.
        Assert.Empty(NotionalLoads.CreateForGravityCases(model, angle));
        Assert.Throws<ArgumentException>(() => NotionalLoads.Create(model, live, angle, LoadDirection.GlobalY));
    }

    /// <summary>
    /// Nas combinações últimas, a imperfeição entra nos dois sentidos com o coeficiente do caso de origem; nas de
    /// serviço não entra. Conferência pela análise: na combinação 1,25·PP + 1,5·SC + imperfeição, a reação
    /// horizontal total é −0,003 × (1,25 × 70,78 + 1,5 × 50) = −0,490425 kN.
    /// </summary>
    [Fact]
    public void ImperfectionsEnterUltimateCombinationsBothWays()
    {
        var (model, _, dead, live, _) = Portal();
        NotionalLoads.CreateForGravityCases(model, 0.003);
        var set = Nbr8681.Edition2025.Generate(model, model.Criteria!);
        Assert.False(set.HasErrors);
        Assert.Equal(set.Combinations.Count, set.ApplyTo(model));

        var ultimate = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal).ToList();
        Assert.All(ultimate, c => Assert.Contains(c.Terms, t => t.Case.Imperfection is not null));
        Assert.All(ultimate, c => Assert.All(c.Terms.Where(t => t.Case.Imperfection is not null), t =>
            Assert.Equal(Math.Abs(c.Terms.First(s => ReferenceEquals(s.Case, t.Case.Imperfection!.Source)).Factor), Math.Abs(t.Factor), 12)));
        Assert.DoesNotContain(
            set.Combinations.Where(c => c.Kind is CombinationKind.ServiceQuasiPermanent or CombinationKind.ServiceFrequent or CombinationKind.ServiceRare),
            c => c.Terms.Any(t => t.Case.Imperfection is not null));

        var target = model.Combinations.Single(c =>
            c.Terms.Count == 4
            && c.Terms.Any(t => ReferenceEquals(t.Case, dead) && t.Factor == 1.25)
            && c.Terms.Any(t => ReferenceEquals(t.Case, live) && t.Factor == 1.5)
            && c.Terms.Where(t => t.Case.Imperfection is not null).All(t => t.Factor > 0));
        var result = CombinationAnalysis.Run(model, target);
        var horizontal = model.Supports.Sum(s => result.Reaction(s.Node.Id).Fx);
        Assert.Equal(-0.003 * (1.25 * 70.78 + 1.5 * 50.0), horizontal, 9);
    }

    /// <summary>O arquivo versão 2 guarda natureza, classes, grupos, imperfeições, combinações geradas e critérios.</summary>
    [Fact]
    public void FormatVersion2RoundTrip()
    {
        var (model, _, dead, live, wind) = Portal();
        live.PsiClass = "uso-deposito";
        model.Criteria!.Level = CriteriaLevel.Expert;
        model.Criteria.Overrides.Add(new CoefficientOverride("psi0:vento", 0.5, "Ensaio em túnel de vento"));
        var wind2 = model.AddLoadCase(new LoadCase("V180") { Nature = LoadNature.Wind, Occurrence = LoadOccurrence.Normal });
        model.AddLoadGroup("Vento", LoadGroupRelation.Alternative, wind, wind2);
        NotionalLoads.Create(model, dead, 0.003, LoadDirection.GlobalX);
        model.AddCombination("do usuário", (dead, 1.0), (live, 1.0));
        Nbr8681.Edition2025.Generate(model, model.Criteria).ApplyTo(model);

        var json = ModelFile.ToJson(model);
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(model.LoadCases.Select(c => (c.Name, c.Nature, c.Occurrence, c.GammaClass, c.PsiClass)),
            copy.LoadCases.Select(c => (c.Name, c.Nature, c.Occurrence, c.GammaClass, c.PsiClass)));
        var imperfection = copy.LoadCases.Single(c => c.Imperfection is not null).Imperfection!;
        Assert.Same(copy.LoadCases[0], imperfection.Source);
        Assert.Equal(0.003, imperfection.Angle);
        Assert.Equal(LoadGroupRelation.Alternative, Assert.Single(copy.LoadGroups).Relation);
        Assert.Equal(model.Combinations.Select(c => (c.Name, c.Kind, c.Description)), copy.Combinations.Select(c => (c.Name, c.Kind, c.Description)));
        Assert.Equal(CriteriaLevel.Expert, copy.Criteria!.Level);
        Assert.Equal("metalica", copy.Criteria.Options[Nbr8681.OptionKeys.Structure]);
        Assert.Equal(new CoefficientOverride("psi0:vento", 0.5, "Ensaio em túnel de vento"), Assert.Single(copy.Criteria.Overrides));

        // Gerar de novo no modelo relido dá as mesmas combinações e mantém a do usuário.
        var before = copy.Combinations.Count;
        Nbr8681.Edition2025.Generate(copy, copy.Criteria).ApplyTo(copy);
        Assert.Equal(before, copy.Combinations.Count);
        Assert.Single(copy.Combinations, c => !c.IsGenerated);
    }

    /// <summary>
    /// Formato 3 (ADR 0046): eixos estruturais, níveis com nome e orientação da seção vão e voltam do arquivo; o
    /// solver os ignora (mesma reação com e sem eles). Arquivo da versão 2 é migrado: sem eixos, sem níveis e com a
    /// orientação desconhecida.
    /// </summary>
    [Fact]
    public void FormatVersion3KeepsAxesLevelsAndOrientation()
    {
        var (model, beam, dead, _, _) = Portal();
        var reaction = LinearStaticAnalysis.Run(model, dead).Reactions.Sum(r => r.Fz);
        model.AddGridAxis(new GridAxis("A", 0, -1, 0, 1));
        model.AddGridAxis(new GridAxis("B", 6, -1, 6, 1) { MinZ = 0, MaxZ = 4 });
        model.AddLevel(new Level("Térreo", 0));
        model.AddLevel(new Level("Cobertura", 4));
        Assert.Throws<ArgumentException>(() => model.AddGridAxis(new GridAxis("a", 1, 0, 2, 0)));
        Assert.Throws<ArgumentException>(() => model.AddGridAxis(new GridAxis("C", 1, 1, 1, 1)));
        Assert.Throws<ArgumentException>(() => model.AddGridAxis(new GridAxis("D", 0, 0, 1, 0) { MinZ = 3, MaxZ = 1 }));
        Assert.Throws<ArgumentException>(() => model.AddLevel(new Level("TÉRREO", 2)));

        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(model.GridAxes, copy.GridAxes);
        Assert.Equal(model.Levels, copy.Levels);
        Assert.Equal((0.0, 4.0), (copy.GridAxes[1].MinZ!.Value, copy.GridAxes[1].MaxZ!.Value));
        Assert.Equal(reaction, LinearStaticAnalysis.Run(copy, copy.LoadCases[0]).Reactions.Sum(r => r.Fz), 12);
        Assert.True(copy.RemoveGridAxis("b"));
        Assert.True(copy.RemoveLevel("Cobertura"));
        Assert.Single(copy.GridAxes);

        // Seção com orientação e perfil de catálogo, gravada e lida de volta.
        var oriented = beam.Section with { AxisOnLocalY = SectionAxis.Y, Profile = new CatalogReference("Gerdau", "W 150 x 13") };
        var model2 = StructuralModel.Plane();
        var a = model2.AddNode(1, 0, 0, 0);
        var b = model2.AddNode(2, 5, 0, 0);
        model2.AddMember(new Member(1, a, b, oriented, beam.Material));
        Assert.Equal(oriented, ModelFile.FromJson(ModelFile.ToJson(model2)).GetMember(1).Section);

        // Versão 2: sem os campos novos; lido, migrado e gravado na versão 3.
        var root = JsonNode.Parse(json)!.AsObject();
        root["format"] = 2;
        root.Remove("gridAxes");
        root.Remove("levels");
        var old = ModelFile.FromJson(root.ToJsonString(), out var fromV2);
        Assert.Equal((2, ModelFile.FormatVersion), (fromV2!.FromVersion, fromV2.ToVersion));
        Assert.Empty(old.GridAxes);
        Assert.Empty(old.Levels);
        Assert.Null(old.Members.First().Section.AxisOnLocalY);
        Assert.Contains(fromV2.Notes, n => n.Contains("orientação"));
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", ModelFile.ToJson(old));
    }

    /// <summary>
    /// Formato 6 (ADR 0049): tipo do material, descrição do caso e camadas. Nada disso muda o cálculo (mesma
    /// reação); o tipo só é gravado quando informado, a descrição quando escrita, e a camada leva os ids, sem os que
    /// não existem mais. Arquivo da versão 5 é lido sem tipos nem camadas, com observação sobre o peso próprio.
    /// </summary>
    [Fact]
    public void FormatVersion6KeepsMaterialKindCaseDescriptionAndLayers()
    {
        var (model, beam, dead, live, _) = Portal();
        var reaction = LinearStaticAnalysis.Run(model, dead).Reactions.Sum(r => r.Fz);
        var plain = ModelFile.ToJson(model);
        Assert.DoesNotContain("\"kind\"", plain);
        Assert.DoesNotContain("\"description\"", plain);
        Assert.DoesNotContain("\"layers\"", plain);

        // Tipo do material: registro imutável; troca-se o material da barra.
        var typed = new Material("aço", 200e6, 77.0) { Kind = MaterialKind.Steel };
        var model6 = StructuralModel.Plane();
        foreach (var n in model.Nodes)
        {
            model6.AddNode(n.Id, n.X, n.Y, n.Z);
        }

        foreach (var m in model.Members)
        {
            model6.AddMember(new Member(m.Id, model6.GetNode(m.Start.Id), model6.GetNode(m.End.Id), m.Section, typed));
        }

        foreach (var sup in model.Supports)
        {
            model6.AddSupport(Support.Fixed(model6.GetNode(sup.Node.Id)));
        }

        var pp = model6.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent, Description = "Peso da estrutura e da cobertura" });
        pp.Add(new MemberUniformLoad(model6.GetMember(beam.Id), LoadDirection.GlobalZ, -10.0));
        model6.AddLayer(new Layer("Pilares", "#FF0000"));
        model6.AddLayer(new Layer("Vigas", Visible: false));
        model6.SetLayer(LayerTarget.Member, 1, "Pilares");
        model6.SetLayer(LayerTarget.Member, 3, "pilares");
        model6.SetLayer(LayerTarget.Member, 2, "Vigas");
        model6.SetLayer(LayerTarget.Node, 2, "Vigas");
        model6.SetLayer(LayerTarget.Support, 1, "Pilares");
        model6.SetLayer(LayerTarget.Member, 99, "Vigas"); // barra que não existe: some na gravação
        Assert.Throws<ArgumentException>(() => model6.SetLayer(LayerTarget.Node, 1, "Lajes"));
        Assert.Throws<ArgumentException>(() => model6.AddLayer(new Layer("VIGAS")));
        Assert.Throws<ArgumentException>(() => model6.AddLayer(new Layer("Lajes", "vermelho")));

        var json = ModelFile.ToJson(model6);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"kind\": \"Steel\"", json);
        Assert.Contains("\"description\": \"Peso da estrutura e da cobertura\"", json);
        Assert.DoesNotMatch(@"\b99\b", json); // número inteiro: o nível das correções passou a ser 199
        var copy = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(MaterialKind.Steel, copy.GetMember(1).Material.Kind);
        Assert.Equal("Peso da estrutura e da cobertura", copy.LoadCases[0].Description);
        Assert.Equal(new[] { "Pilares", "Vigas" }, copy.Layers.Select(l => l.Name));
        Assert.Equal("#FF0000", copy.Layers[0].Color);
        Assert.Equal(Layer.DefaultColor, copy.Layers[1].Color);
        Assert.False(copy.Layers[1].Visible);
        Assert.Equal("Pilares", copy.LayerOf(LayerTarget.Member, 3));
        Assert.Equal("Vigas", copy.LayerOf(LayerTarget.Node, 2));
        Assert.Equal("Pilares", copy.LayerOf(LayerTarget.Support, 1));
        Assert.Null(copy.LayerOf(LayerTarget.Member, 99));
        Assert.Equal(reaction, LinearStaticAnalysis.Run(copy, copy.LoadCases[0]).Reactions.Sum(r => r.Fz), 12);

        // Apagar a camada tira os objetos dela.
        Assert.True(copy.RemoveLayer("vigas"));
        Assert.Null(copy.LayerOf(LayerTarget.Member, 2));

        // A descrição do caso vai para os dados do memorial.
        var memorial = MemorialBuilder.Build(model6, Nbr8681.Edition2025);
        Assert.Equal("Peso da estrutura e da cobertura", memorial.Cases.Single(c => c.Name == "PP").Description);

        // Versão 5: sem tipos nem camadas; nota sobre o γ do peso próprio, e o mesmo texto na volta.
        var root = JsonNode.Parse(plain)!.AsObject();
        root["format"] = 5;
        var v5 = ModelFile.FromJson(root.ToJsonString(), out var fromV5);
        Assert.Equal((5, ModelFile.FormatVersion), (fromV5!.FromVersion, fromV5.ToVersion));
        Assert.Contains(fromV5.Notes, n => n.Contains("tipo", StringComparison.Ordinal));
        Assert.Empty(v5.Layers);
        Assert.Equal(plain, ModelFile.ToJson(v5));
    }

    /// <summary>
    /// Formato 5 (ADR 0048): o motor oficial vai no arquivo como "reacao", "opensees" ou "comparacao", omitido quando
    /// é o padrão; o solver do Reação não o lê (mesma reação). Arquivo da versão 4 fica com o motor do Reação, e um
    /// código desconhecido é recusado com mensagem.
    /// </summary>
    [Fact]
    public void FormatVersion5KeepsTheOfficialEngine()
    {
        var (model, _, dead, _, _) = Portal();
        var reaction = LinearStaticAnalysis.Run(model, dead).Reactions.Sum(r => r.Fz);
        Assert.Equal(AnalysisEngine.Reacao, model.Analysis.Engine);
        var plain = ModelFile.ToJson(model);
        Assert.DoesNotContain("\"analysis\"", plain);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", plain);
        Assert.Throws<ArgumentNullException>(() => model.Analysis = null!);

        foreach (var (engine, code) in new[] { (AnalysisEngine.OpenSees, "opensees"), (AnalysisEngine.Comparison, "comparacao") })
        {
            model.Analysis = new AnalysisSettings { Engine = engine };
            var json = ModelFile.ToJson(model);
            Assert.Contains($"\"engine\": \"{code}\"", json);
            var copy = ModelFile.FromJson(json, out var none);
            Assert.Null(none);
            Assert.Equal(engine, copy.Analysis.Engine);
            Assert.Equal(json, ModelFile.ToJson(copy));
            Assert.Equal(reaction, LinearStaticAnalysis.Run(copy, copy.LoadCases[0]).Reactions.Sum(r => r.Fz), 12);
        }

        // Escolher o Reação de volta tira o bloco do arquivo.
        model.Analysis = new AnalysisSettings { Engine = AnalysisEngine.Reacao };
        Assert.Equal(plain, ModelFile.ToJson(model));
        Assert.True(AnalysisSettings.TryParse("reacao", out var reacao) && reacao == AnalysisEngine.Reacao);
        Assert.False(AnalysisSettings.TryParse("OpenSees", out _));

        // Versão 4: sem o bloco; lida com o motor padrão.
        var root = JsonNode.Parse(plain)!.AsObject();
        root["format"] = 4;
        var v4 = ModelFile.FromJson(root.ToJsonString(), out var fromV4);
        Assert.Equal((4, ModelFile.FormatVersion), (fromV4!.FromVersion, fromV4.ToVersion));
        Assert.Equal(AnalysisSettings.Default, v4.Analysis);

        root["format"] = 5;
        root["analysis"] = new JsonObject { ["engine"] = "ansys" };
        var error = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString()));
        Assert.Contains("ansys", error.Message);
    }

    /// <summary>
    /// Formato 4 (ADR 0047): dados gerais do projeto no modelo e no arquivo, sem efeito no cálculo. Arquivo da
    /// versão 3 sem dados é migrado em branco; arquivo com o bloco provisório "projeto" da interface (ADR 0021) tem
    /// os dados levados para o modelo, e o bloco não volta na gravação.
    /// </summary>
    [Fact]
    public void FormatVersion4KeepsProjectInfoAndMigratesTheProvisionalBlock()
    {
        var (model, _, dead, _, _) = Portal();
        var reaction = LinearStaticAnalysis.Run(model, dead).Reactions.Sum(r => r.Fz);
        Assert.True(model.Project.IsEmpty);
        Assert.DoesNotContain("\"project\"", ModelFile.ToJson(model));
        var info = new ProjectInfo
        {
            Work = "Galpão 20 x 18", Client = "Sardo Engenharia", Location = "Belém-PA", Engineer = "Eng. Responsável",
            Registration = "CREA-PA 000000", Revision = "R01", Date = "02/12/2026", Description = "Galpão em pórticos de aço",
        };
        model.Project = info;
        Assert.Throws<ArgumentNullException>(() => model.Project = null!);

        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"project\"", json);
        var copy = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(info, copy.Project);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(reaction, LinearStaticAnalysis.Run(copy, copy.LoadCases[0]).Reactions.Sum(r => r.Fz), 12);

        // Versão 3 sem dados gerais: migrada em branco.
        var root = JsonNode.Parse(json)!.AsObject();
        root["format"] = 3;
        root.Remove("project");
        var v3 = ModelFile.FromJson(root.ToJsonString(), out var fromV3);
        Assert.Equal((3, ModelFile.FormatVersion), (fromV3!.FromVersion, fromV3.ToVersion));
        Assert.True(v3.Project.IsEmpty);

        // Versão 3 com o bloco provisório "projeto", como a interface gravava (ADR 0021).
        root["projeto"] = new JsonObject
        {
            ["obra"] = info.Work, ["cliente"] = info.Client, ["local"] = info.Location, ["responsavel"] = info.Engineer,
            ["registro"] = info.Registration, ["revisao"] = info.Revision, ["data"] = info.Date, ["descricao"] = info.Description,
        };
        var legacy = ModelFile.FromJson(root.ToJsonString(), out var fromBlock);
        Assert.Equal(info, legacy.Project);
        Assert.Contains(fromBlock!.Notes, n => n.Contains("bloco provisório"));
        var rewritten = ModelFile.ToJson(legacy);
        Assert.DoesNotContain("\"projeto\"", rewritten);
        Assert.Equal(json, rewritten);

        // Bloco incompleto: os campos que faltam ficam em branco.
        root["projeto"] = new JsonObject { ["obra"] = "Só a obra" };
        Assert.Equal(new ProjectInfo { Work = "Só a obra" }, ModelFile.FromJson(root.ToJsonString()).Project);
    }

    /// <summary>
    /// Arquivo da versão 1 (sem natureza, grupos, tipo de combinação nem critérios): é lido, o caso com peso próprio
    /// vira permanente, os demais ficam sem natureza, as combinações continuam do usuário e a gravação sai na versão 2.
    /// </summary>
    [Fact]
    public void FormatVersion1IsMigrated()
    {
        var (model, _, dead, live, _) = Portal();
        model.Criteria = null;
        model.AddCombination("1,4 g + 1,4 q", (dead, 1.4), (live, 1.4));
        var root = JsonNode.Parse(ModelFile.ToJson(model))!.AsObject();
        root["format"] = 1;
        root.Remove("loadGroups");
        root.Remove("criteria");
        foreach (var c in root["loadCases"]!.AsArray())
        {
            foreach (var key in new[] { "nature", "occurrence", "gammaClass", "psiClass", "imperfection" })
            {
                c!.AsObject().Remove(key);
            }
        }

        foreach (var c in root["combinations"]!.AsArray())
        {
            c!.AsObject().Remove("kind");
            c.AsObject().Remove("description");
        }

        var old = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.NotNull(migration);
        Assert.Equal((1, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Equal(new[] { LoadNature.Permanent, LoadNature.Unspecified, LoadNature.Unspecified }, old.LoadCases.Select(c => c.Nature));
        Assert.Equal(CombinationKind.User, Assert.Single(old.Combinations).Kind);
        Assert.Null(old.Criteria);
        Assert.Contains(migration.Notes, n => n.Contains("SC"));
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", ModelFile.ToJson(old));

        // A migração não muda o cálculo: mesma reação vertical do caso PP (70,78 kN, ver NotionalLoadsFollowGravityLoads).
        Assert.Equal(70.78, LinearStaticAnalysis.Run(old, old.LoadCases[0]).Reactions.Sum(r => r.Fz), 9);

        var future = root.DeepClone().AsObject();
        future["format"] = ModelFile.FormatVersion + 1;
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(future.ToJsonString()));
    }

    /// <summary>
    /// Importação de cargas por CSV com ponto e vírgula e decimal com vírgula. Conferência pela estática: o caso
    /// "Alvenaria" tem 6,5 kN/m em 6 m (39 kN) mais 12,5 kN concentrados → reação vertical total 51,5 kN.
    /// </summary>
    [Fact]
    public void CsvImport()
    {
        var (model, beam, _, live, _) = Portal();
        var csv = string.Join("\n",
            "Caso;Natureza;Tipo;Alvo;Direção;Valor;Valor2;Posição;Posição2;Projetada",
            "# cargas de alvenaria",
            "Alvenaria;permanente;uniforme;2;Z;-6,5;;;;",
            "Alvenaria;;pontual;2;Z;-12,5;;1,5;;",
            "SC;;nodal;3;FZ;-8;;;;",
            "Vento 90;vento;distribuida;1;X;1,2;2,4;0;4;não",
            "");
        var result = LoadTableCsv.Import(model, csv);
        Assert.True(result.Succeeded, string.Join(" | ", result.Errors.Select(e => $"{e.Line}: {e.Message}")));
        Assert.Equal(4, result.LoadsAdded);
        Assert.Equal(new[] { "Alvenaria", "Vento 90" }, result.CreatedCases.Select(c => c.Name));
        Assert.Equal(LoadNature.Permanent, result.CreatedCases[0].Nature);
        Assert.Equal(LoadNature.Wind, result.CreatedCases[1].Nature);
        Assert.Equal(-8.0, Assert.Single(live.NodalLoads, l => l.Node.Id == 3).Fz);
        Assert.Equal(51.5, LinearStaticAnalysis.Run(model, result.CreatedCases[0]).Reactions.Sum(r => r.Fz), 9);
        var wind = Assert.Single(result.CreatedCases[1].DistributedLoads);
        Assert.Equal((1.2, 2.4, 0.0, 4.0), (wind.StartValue, wind.EndValue, wind.StartPosition, wind.EndPosition!.Value));
        Assert.Same(beam, result.CreatedCases[0].UniformLoads[0].Member);

        // Com vírgula como separador, o decimal é ponto.
        var comma = LoadTableCsv.Import(model, "case,type,target,direction,value\nSC,nodal,2,FX,1.5\n");
        Assert.True(comma.Succeeded);
        Assert.Contains(live.NodalLoads, l => l.Fx == 1.5);
    }

    /// <summary>
    /// Importação de temperatura, alongamento, recalque e cargas em casca. Conferência por soluções fechadas numa
    /// barra biengastada de 4 m, com E = 200·10⁶ kN/m², A = 0,01 m² e α = 1,2·10⁻⁵ /°C:
    /// ΔT = 30 °C dá N = E·A·α·ΔT = 720 kN; alongamento imposto de 1 mm dá N = E·A·δ/L = 500 kN.
    /// </summary>
    [Fact]
    public void CsvImportOfImposedDeformationsAndShellLoads()
    {
        var model = StructuralModel.Plane();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        model.AddMember(new Member(1, a, b, Section.Plane("barra", 0.01, 1e-4), new Material("aço", 200e6, ThermalExpansion: 1.2e-5)));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var csv = string.Join("\n",
            "caso;natureza;tipo;alvo;direcao;valor;valor2",
            "Temperatura;temperatura;temperatura;1;U;30;",
            "Montagem;permanente;alongamento;1;;0,001;",
            "Recalque;permanente;recalque;2;UZ;-0,01;",
            "Momento;variavel;momento-distribuido;1;Y;2;4");
        var result = LoadTableCsv.Import(model, csv);
        Assert.True(result.Succeeded, string.Join(" | ", result.Errors.Select(e => $"{e.Line}: {e.Message}")));
        Assert.Equal(4, result.LoadsAdded);
        var (temperature, assembly, settlement, moment) = (result.CreatedCases[0], result.CreatedCases[1], result.CreatedCases[2], result.CreatedCases[3]);
        Assert.Equal(LoadNature.Temperature, temperature.Nature);
        Assert.Equal(720.0, Math.Abs(LinearStaticAnalysis.Run(model, temperature).Reaction(1).Fx), 6);
        Assert.Equal(500.0, Math.Abs(LinearStaticAnalysis.Run(model, assembly).Reaction(1).Fx), 6);
        Assert.Equal(-0.01, Assert.Single(settlement.SupportDisplacements).Uz);
        var m = Assert.Single(moment.DistributedMoments);
        Assert.Equal((2.0, 4.0), (m.StartValue, m.EndValue));

        var errors = LoadTableCsv.Import(model, "caso;tipo;alvo;direcao;valor\nX;recalque;3;UZ;-0,01\nX;temperatura;1;W;5\nX;pressao-casca;9;LZ;-1").Errors;
        Assert.Equal(new[] { 2, 3, 4 }, errors.Select(e => e.Line));

        var space = new StructuralModel();
        var n = new[] { space.AddNode(1, 0, 0, 0), space.AddNode(2, 1, 0, 0), space.AddNode(3, 1, 1, 0), space.AddNode(4, 0, 1, 0) };
        var shell = space.AddShell(new ShellElement(7, n[0], n[1], n[2], n[3], 0.1, new Material("C30", 27e6)));
        var shells = LoadTableCsv.Import(space, "caso;tipo;alvo;direção;valor\nPiso;pressão-casca;7;Z;-2,5\nPiso;pressao-casca;7;LZ;-1\nT;temperatura-casca;7;G;10");
        Assert.True(shells.Succeeded, string.Join(" | ", shells.Errors.Select(e => $"{e.Line}: {e.Message}")));
        var pressures = shells.CreatedCases[0].ShellPressures;
        Assert.Equal(new[] { (-2.5, ShellLoadDirection.GlobalZ), (-1.0, ShellLoadDirection.LocalZ) }, pressures.Select(p => (p.Value, p.Direction)));
        Assert.All(pressures, p => Assert.Same(shell, p.Shell));
        var gradient = Assert.Single(shells.CreatedCases[1].ShellTemperatures);
        Assert.Equal((0.0, 10.0), (gradient.Uniform, gradient.Gradient));
    }

    /// <summary>Tabela com erro não altera o modelo e aponta a linha de cada erro.</summary>
    [Fact]
    public void CsvImportIsAllOrNothing()
    {
        var (model, _, _, live, _) = Portal();
        var cases = model.LoadCases.Count;
        var loads = live.NodalLoads.Count;
        var csv = string.Join("\n",
            "caso;tipo;alvo;direcao;valor;natureza",
            "SC;nodal;3;FZ;-8;",
            "SC;nodal;99;FZ;-8;",
            "Novo;uniforme;2;W;-1;",
            "Novo;carga;2;Z;abc;",
            "SC;nodal;3;FZ;-1;vento");
        var result = LoadTableCsv.Import(model, csv);
        Assert.False(result.Succeeded);
        Assert.Equal(new[] { 3, 4, 5, 6 }, result.Errors.Select(e => e.Line));
        Assert.Equal(cases, model.LoadCases.Count);
        Assert.Equal(loads, live.NodalLoads.Count);
        Assert.Contains("coluna", Assert.Single(LoadTableCsv.Import(model, "caso;tipo;alvo;valor\n").Errors).Message);
    }

    /// <summary>
    /// Dados da NBR 6120:2019, conferidos contra o texto: Tabela 1 (5.3, pesos específicos, 64 linhas) e Tabela 10
    /// (6.2, cargas de uso, 190 linhas). Valores de referência: concreto armado 25 kN/m³; aço 77 a 78,5 (77,8) kN/m³;
    /// dormitórios residenciais 1,5 kN/m²; sala de aula 3 kN/m², sem redução; loja com mezanino metálico 7,5 kN/m²
    /// e 20 kN; depósito de supermercado 20 kN/m² até 3 m de altura de estoque.
    /// </summary>
    [Fact]
    public void Nbr6120DataIsQueryable()
    {
        var code = Nbr6120.Edition2019;
        Assert.Equal("NBR6120:2019", code.Id);
        Assert.Equal(DataStatus.Reviewed, code.Status);
        Assert.Equal(190, code.UseLoads.Count);
        Assert.Equal(64, code.MaterialWeights.Count);
        Assert.Equal(code.UseLoads.Count, code.UseLoads.Select(u => u.Id).Distinct().Count());
        Assert.Equal(code.MaterialWeights.Count, code.MaterialWeights.Select(u => u.Id).Distinct().Count());
        Assert.All(code.UseLoads, u => Assert.True(u.Distributed > 0 && u.Source.Table == "Tabela 10" && u.Source.Item == "6.2", u.Id));
        Assert.All(code.MaterialWeights, m => Assert.True(
            m.Weight > 0 && m.Source.Table == "Tabela 1" && m.Source.Item == "5.3"
            && (m.Minimum ?? m.Weight) <= m.Weight && m.Weight <= (m.Maximum ?? m.Weight), m.Id));

        Assert.Equal(25.0, Assert.Single(code.SearchMaterialWeights("concreto armado")).Weight);
        var steel = code.FindMaterialWeight("aco")!;
        Assert.Equal((77.8, 77.0, 78.5), (steel.Weight, steel.Minimum!.Value, steel.Maximum!.Value));

        var bedroom = Assert.Single(code.SearchUseLoads("residenciais dormitorios"));
        Assert.Equal(1.5, bedroom.Distributed);
        Assert.True(bedroom.ReductionAllowed);
        var classroom = Assert.Single(code.SearchUseLoads("escolas sala de aula"));
        Assert.Equal(3.0, classroom.Distributed);
        Assert.False(classroom.ReductionAllowed);
        var mezzanine = Assert.Single(code.UseLoads, u => u.Place == "Lojas com mezanino metálico");
        Assert.Equal((7.5, 20.0), (mezzanine.Distributed, mezzanine.Concentrated!.Value));
        var storage = Assert.Single(code.SearchUseLoads("supermercados depositos"));
        Assert.Equal(20.0, storage.Distributed);
        Assert.Contains("5 kN/m²", storage.Note);
        Assert.Empty(code.SearchUseLoads("heliponto lunar"));
    }

    /// <summary>
    /// Componentes construtivos da NBR 6120:2019, item 5.4, Tabelas 2 a 9 (192 linhas), conferidos contra o texto.
    /// Valores de referência: alvenaria de vedação de bloco cerâmico vazado de 14 cm com 2 cm de revestimento por
    /// face, 1,9 kN/m² (Tabela 2); drywall 0,5 kN/m² (Tabela 3); telha cerâmica em geral 0,45 kN/m² (Tabela 5);
    /// forro de gesso acartonado 0,25 kN/m² (Tabela 8); tubo DN 100 schedule 40 cheio d'água 239,2 N/m (Tabela 9).
    /// Conferência de coerência da Tabela 2: cada centímetro de revestimento por face acrescenta 2 × 0,01 × 19 =
    /// 0,38 kN/m², que a tabela arredonda para 0,3 a 0,5.
    /// </summary>
    [Fact]
    public void Nbr6120ComponentsAreQueryable()
    {
        var code = Nbr6120.Edition2019;
        Assert.Equal(192, code.Components.Count);
        Assert.Equal(code.Components.Count, code.Components.Select(c => c.Id).Distinct().Count());
        Assert.Equal(
            new[] { "Tabela 2", "Tabela 3", "Tabela 4", "Tabela 5", "Tabela 6", "Tabela 7", "Tabela 8", "Tabela 9" },
            code.Components.Select(c => c.Source.Table).Distinct());
        Assert.All(code.Components, c => Assert.True(
            c.Weight > 0 && c.Source.Item == "5.4" && c.Unit is "kN/m²" or "kN/m³" or "kN/m"
            && (c.Minimum ?? c.Weight) <= c.Weight && c.Weight <= (c.Maximum ?? c.Weight), c.Id));
        Assert.All(code.Components.Where(c => c.Source.Table == "Tabela 7"), c => Assert.Equal("kN/m³", c.Unit));
        Assert.All(code.Components.Where(c => c.Source.Table == "Tabela 9"), c => Assert.Equal("kN/m", c.Unit));

        var wall = Assert.Single(code.Components, c =>
            c.Component == "Bloco cerâmico vazado (furo horizontal)" && c.Thickness == 14 && c.CoatingPerFace == 2);
        Assert.Equal((1.9, "kN/m²", "Alvenaria de vedação"), (wall.Weight, wall.Unit, wall.Group));
        Assert.Equal(0.5, Assert.Single(code.SearchComponents("drywall")).Weight);
        Assert.Equal(0.45, Assert.Single(code.SearchComponents("telha ceramica em geral"), c => c.Source.Table == "Tabela 5").Weight);
        Assert.Equal(0.25, Assert.Single(code.SearchComponents("forro gesso acartonado")).Weight);
        Assert.Equal(0.2392, Assert.Single(code.SearchComponents("tubo dn 100 schedule 40")).Weight, 10);
        Assert.Equal(3, code.SearchComponents("tubo dn 200").Count);

        // Tabela 2: mesma parede, revestimento crescente, peso crescente em 0,3 a 0,5 kN/m² por centímetro por face.
        foreach (var group in code.Components.Where(c => c.Source.Table == "Tabela 2").GroupBy(c => (c.Component, c.Thickness)))
        {
            var byCoating = group.OrderBy(c => c.CoatingPerFace).ToList();
            for (var i = 1; i < byCoating.Count; i++)
            {
                Assert.InRange(byCoating[i].Weight - byCoating[i - 1].Weight, 0.3 - 1e-9, 0.5 + 1e-9);
            }
        }
    }

    /// <summary>Memorial básico: modelo, critérios, casos e combinações, cada coeficiente com a tabela de origem.</summary>
    [Fact]
    public void MemorialCarriesTheSourceOfEachCoefficient()
    {
        var (model, _, dead, live, _) = Portal();
        model.AddCombination("do usuário", (dead, 1.0), (live, 1.0));
        Nbr8681.Edition2025.Generate(model, model.Criteria!).ApplyTo(model);
        var memorial = MemorialBuilder.Build(model);

        Assert.Equal((4, 3, 2), (memorial.Model.Nodes, memorial.Model.Members, memorial.Model.Supports));
        Assert.Equal(3, Assert.Single(memorial.Model.Materials).Members);
        Assert.Equal("NBR8681:2025", memorial.Criteria.Code!.Id);
        Assert.Equal("metalica", memorial.Criteria.Options.Single(o => o.Key == Nbr8681.OptionKeys.Structure).Value);
        Assert.DoesNotContain(memorial.Criteria.Issues, i => i.Id == "DADOS_A_CONFERIR");
        Assert.Equal(DataStatus.Reviewed, memorial.Criteria.Code.Status);

        var pp = memorial.Cases.Single(c => c.Name == "PP");
        Assert.Equal("pp-metalica", pp.GammaClass);
        Assert.Equal(1.0, pp.SelfWeightFactor);
        Assert.Equal(1, pp.LoadCount);
        Assert.Equal(1.25, pp.Coefficients.Single(c => c.Symbol == "γg (normal, desfavorável)").Value);
        var sc = memorial.Cases.Single(c => c.Name == "SC");
        Assert.Equal(new[] { 0.5, 0.4, 0.3 }, sc.Coefficients.Where(c => c.Symbol.StartsWith('ψ')).Select(c => c.Value));

        Assert.All(memorial.Combinations, c => Assert.True(c.Traceable));
        var user = memorial.Combinations.Single(c => c.Kind == CombinationKind.User);
        Assert.Null(user.Rule);
        Assert.Equal("1·PP + 1·SC", user.Description);
        var generated = memorial.Combinations.Where(c => c.Kind != CombinationKind.User).ToList();
        Assert.NotEmpty(generated);
        Assert.All(generated, c => Assert.NotNull(c.Rule));
        Assert.All(generated.Where(c => c.Kind == CombinationKind.UltimateNormal).SelectMany(c => c.Terms), t =>
        {
            Assert.NotEmpty(t.Coefficients);
            Assert.All(t.Coefficients, k => Assert.StartsWith("Tabela", k.Source!.Table));
            Assert.Equal(t.Factor, t.Coefficients.Aggregate(1.0, (p, k) => p * k.Value), 12);
        });

        // Critérios mudaram depois da geração: o memorial acusa as combinações desatualizadas.
        model.Criteria!.Options[Nbr8681.OptionKeys.Structure] = "moldada-no-local";
        var stale = MemorialBuilder.Build(model);
        Assert.Contains(stale.Criteria.Issues, i => i.Id == "COMBINACOES_DESATUALIZADAS");
        Assert.Contains(stale.Combinations, c => !c.Traceable);

        // O memorial diz com que motor os números foram obtidos (ADR 0017).
        Assert.Equal((AnalysisEngine.Reacao, "reacao"), (memorial.Analysis.Engine, memorial.Analysis.Code));
        model.Analysis = new AnalysisSettings { Engine = AnalysisEngine.OpenSees };
        var withOpenSees = MemorialBuilder.Build(model).Analysis;
        Assert.Equal((AnalysisEngine.OpenSees, "opensees"), (withOpenSees.Engine, withOpenSees.Code));
        Assert.Contains("OpenSees", withOpenSees.Description);
        Assert.Contains("comparados", MemorialAnalysis.From(new AnalysisSettings { Engine = AnalysisEngine.Comparison }).Description);

        var bare = new StructuralModel();
        Assert.Contains(MemorialBuilder.Build(bare).Criteria.Issues, i => i.Id == "SEM_CRITERIOS");
    }

    /// <summary>
    /// Do critério ao resultado: viga biapoiada de 6 m com g = 10 kN/m e q = 5 kN/m. Maior reação de apoio nas
    /// combinações últimas normais: (1,35 × 10 + 1,5 × 5) × 6 / 2 = 63 kN (NBR 8681:2025, 5.1.3.1, Tabelas 1 e 4).
    /// </summary>
    [Fact]
    public void GeneratedCombinationsRunInTheSolver()
    {
        var model = StructuralModel.Plane();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("V", 0.1, 2e-3), new Material("C30", 27e6)));
        model.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        model.AddSupport(Support.RollerZ(b));
        var g = model.AddLoadCase(new LoadCase("g") { Nature = LoadNature.Permanent, GammaClass = "pp-moldada-no-local" });
        g.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10));
        var q = model.AddLoadCase(new LoadCase("q") { Nature = LoadNature.Variable, PsiClass = "uso-sem-predominancia" });
        q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -5));
        model.Criteria = new ProjectCriteria { Code = "NBR8681:2025", Level = CriteriaLevel.Advanced };
        var code = CodeRegistry.For(model)!;
        code.Actions!.Generate(model, model.Criteria).ApplyTo(model);

        var ultimate = model.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal).ToList();
        var results = CombinationAnalysis.Run(model, ultimate);
        Assert.Equal(63.0, results.Max(r => r.Reaction(1).Fz), 9);
        Assert.Equal(30.0, results.Min(r => r.Reaction(1).Fz), 9);
    }
}
