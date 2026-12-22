using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Roteiros completos pelo assistente, como o usuário pede numa frase: "crie um galpão de 20 × 40 m em Belém e dimensione"
/// e "crie um prédio de concreto de 5 andares". Só operações de reacao_propor aprovadas como na tela e as ferramentas de
/// leitura; nenhum número de engenharia sai do assistente: V0 vem das isopletas, os perfis do verificador e o resto do
/// solver e da norma.
/// </summary>
public sealed class AssistantRoutesTests
{
    // Belém (PA), centro: coordenadas geográficas que o cliente de IA traz do nome da cidade; o V0 sai do mapa.
    private const double Lat = -1.4558, Lon = -48.4902;

    [Fact]
    public void Galpao_20_x_40_em_Belem_dimensionado_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":20,"modulos":[5,5,5,5,5,5,5,5],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,
              "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50,80 x 4,76",
              "material":"MR250","apoio":"rotula"}]
            """);
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[20,0,0],[20,0,6],[10,0,8],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,40,0],[20,40,0],[20,40,6],[10,40,8],[0,40,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,40,0],[0,40,6],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[20,0,0],[20,40,0],[20,40,6],[20,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,6],[0,40,6],[10,40,8],[10,0,8]],"vao":[1,0,0.2]},
             {"tipo":"acrescentar_pano","contorno":[[10,0,8],[10,40,8],[20,40,6],[20,0,6]],"vao":[1,0,-0.2]},
             {"tipo":"gerar_vento","v0":0,"latitude":{{Lat}},"longitude":{{Lon}},"cpi":[0.2],"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"}]
            """);
        Assert.Equal(Reacao.Codes.Nbr.Nbr6123.Edition2023.BasicSpeedAt(Lon, Lat), s.Document.Wind!.V0);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        void T(string what) => TestContext.Current.TestOutputHelper?.WriteLine($"T {what}: {sw.Elapsed.TotalSeconds:0.0} s");
        T("montagem");
        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            System.Text.Json.JsonSerializer.Deserialize<Reacao.Editor.Assistant.ProposalOperation[]>("""[{"tipo":"dimensionar_aco"}]""", ProposalTools.JsonOptions)!);
        var mass = sizing.Changes[0].Single(c => c.Alvo == "massa de aço dos grupos");
        TestContext.Current.TestOutputHelper?.WriteLine($"massa: {mass.Antes} → {mass.Depois}; " + string.Join("; ", sizing.Changes[0].Take(6).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        T("dimensionar");
        var before = s.History.Current;
        Assert.True(sizing.Apply(s.History, [0]));
        T("aplicar");
        Assert.True(s.History.CanUndo);

        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            T("verificacoes");
            var review = DesignTools.Review(path);
            T("revisao");
            Assert.Empty(review.CargasSemDestino);
            Assert.Empty(review.PanosSemVento);
            var memorial = ExportTools.Export("memorial", folder, "galpao-belem", path: path);
            Assert.Contains("<html", File.ReadAllText(memorial.Gravados.Single()), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }

        // Desfazer em um passo volta aos perfis de antes da troca.
        s.History.Undo();
        Assert.Same(before, s.History.Current);
    }

    [Fact]
    public void Predio_de_concreto_de_5_andares_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[5,5,5],"vaosY":[5,5],"alturas":[3,3,3,3,3],
              "secaoPilar":"Ret 30x60","secaoViga":"Ret 20x50","material":"C30","apoio":"engaste"}]
            """);
        var slabs = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""
            {"tipo":"acrescentar_placa","contorno":[[0,0,{{3 * i}}],[15,0,{{3 * i}}],[15,10,{{3 * i}}],[0,10,{{3 * i}}]],"espessura":0.12,"material":"C30","malha":1}
            """));
        Approve(s, $"[{slabs}]");
        var plates = string.Join(",", s.Document.Plates.Keys);
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_laje","caso":"G","lajes":[{{plates}}],"valor":-1.5},
             {"tipo":"carga_laje","caso":"Q","lajes":[{{plates}}],"valor":-2},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[15,0,0],[15,0,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,10,0],[15,10,0],[15,10,15],[0,10,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,10,0],[0,10,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[15,0,0],[15,10,0],[15,10,15],[15,0,15]]},
             {"tipo":"gerar_vento","v0":0,"latitude":{{Lat}},"longitude":{{Lon}},"cpi":[0],"categoria":"IV","grupoS3":2},
             {"tipo":"gerar_combinacoes"}]
            """);

        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.All(checks.Barras, b => Assert.Equal("NBR 6118", b.Norma));
            TestContext.Current.TestOutputHelper?.WriteLine($"resumo: {checks.Resumo}");
            var stability = StabilityTools.Stability(path);
            TestContext.Current.TestOutputHelper?.WriteLine(System.Text.Json.JsonSerializer.Serialize(stability).Length + " B de estabilidade");
            var concrete = ConcreteTools.Concrete(path);
            Assert.Equal(5, concrete.Lajes.Count);
            var review = DesignTools.Review(path);
            Assert.Empty(review.CargasSemDestino);
            Assert.Contains(review.VerificacoesOmitidas.Fora, f => f.Contains("sem fundação")); // a revisão lembra das fundações
            var memorial = ExportTools.Export("memorial", folder, "predio-5", path: path, nivel: "resumo");
            Assert.Contains("NBR 6118", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Vento nas barras pelo assistente (vento_barras): os pilares de um pórtico, como barras isoladas, recebem um caso por
    /// direção no grupo "Vento nas barras", com as mesmas cargas da chamada da tela (MemberWindLoads.IsolatedBars com a
    /// pressão do vento do projeto); sem vento definido, a proposta é recusada com o motivo.
    /// </summary>
    [Fact]
    public void Vento_nas_barras_pela_proposta_igual_ao_da_tela()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 200 x 26,6","secaoViga":"W 200 x 26,6","material":"MR250","apoio":"engaste"}]
            """);
        var columns = s.Document.Members.Values.Where(m => m.Start.Z != m.End.Z).Select(m => m.Id).ToList();
        var op = new Reacao.Editor.Assistant.MemberWindOp(columns, "isoladas");
        var refused = Assert.Throws<Reacao.Editor.Assistant.ProposalException>(() => Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "", [op]));
        Assert.Contains("gerar_vento", refused.Message);

        var wind = new Reacao.Core.Model.WindSettings { V0 = 30, Category = "III", S3Group = 3 };
        s.History.Execute(Reacao.Editor.Editing.WindEdits.Set(wind));
        var p = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "vento nos pilares", [op]);
        Assert.Contains(p.Changes[0], c => c.Alvo == "caso Vento nas barras 0°" && c.Depois.Contains("área de sombra"));
        Assert.True(p.Apply(s.History, [0]));

        var code = Reacao.Codes.Nbr.Nbr6123.Edition2023;
        var model = Reacao.Editor.Document.ModelBridge.ToModel(s.Document);
        var members = model.Members.Where(m => columns.Contains(m.Id)).ToList();
        var pts = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { pts.Max(x => x.X) - pts.Min(x => x.X), pts.Max(x => x.Y) - pts.Min(x => x.Y), pts.Max(x => x.Z) - pts.Min(x => x.Z) }.Max();
        var q = Reacao.Codes.Wind.MemberWindLoads.Pressure(code, 30, 1, Reacao.Codes.Nbr.TerrainCategory.III, code.ClassFor(largest), 3);
        foreach (var a in new[] { 0.0, 90.0 })
        {
            var screen = Reacao.Codes.Wind.MemberWindLoads.IsolatedBars("x", members, code, q, a).Case;
            var made = model.LoadCases.Single(c => c.Name == $"Vento nas barras {a:0}°");
            Assert.NotEmpty(made.UniformLoads.Cast<object>().Concat(made.DistributedLoads));
            Assert.Equal(screen.UniformLoads.Sum(l => l.Value) + screen.DistributedLoads.Sum(l => l.StartValue + l.EndValue),
                made.UniformLoads.Sum(l => l.Value) + made.DistributedLoads.Sum(l => l.StartValue + l.EndValue), 9);
        }

        Assert.Contains(s.Document.LoadGroups, g => g.Name == Reacao.Editor.Editing.WindEdits.MemberGroupName);
    }
}
