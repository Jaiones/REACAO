using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Regressão da varredura de omissões silenciosas (22/12): cada caso é um modelo em que o Reação já mostrou "atende"
/// sem ter feito a verificação que a norma pede. O caso falha se a barra voltar a sair "atende" sem a verificação (ou
/// sem a nota de pendência). A lista do que foi achado, da frente dona e do estado está em docs/validacao.md
/// ("Omissões silenciosas").
/// </summary>
public sealed class OmissionRegressionTests
{
    // Casos ligados à espera da correção da frente dona: tirar o Skip quando o PR dela entrar no main.
    private const string EsperaNormas = "Aguarda a frente Normas (flecha sem combinação de serviço: nem verificação nem nota)";
    private const string EsperaVento = "Aguarda o PR da frente Vento (cumeeira paralela ao lado menor com o Ce de EG na água inteira)";

    /// <summary>Balanço de 3 m no eixo X a z = 3, engastado, com G (peso próprio), Q na ponta e combinações geradas.</summary>
    private static (string Path, int Member) Cantilever(string section, string material, string tipLoad, double length = 3,
        bool vertical = false, bool selfWeight = true, string? afterCombinations = null)
    {
        var s = new DocumentSession();
        var end = vertical ? $"\"xf\":0,\"yf\":0,\"zf\":{length}" : $"\"xf\":{length},\"yf\":0,\"zf\":0";
        Approve(s, $$"""
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,{{end}},"secao":"{{section}}","material":"{{material}}"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"}]
            """);
        var tip = s.Document.Nodes.Values.Single(n => n.X != 0 || n.Z != 0).Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":{{(selfWeight ? "true" : "false")}}},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{tip}}],{{tipLoad}}},
             {"tipo":"gerar_combinacoes"}{{(afterCombinations is null ? "" : "," + afterCombinations.Replace("TIP", tip.ToString()))}}]
            """);
        return (Save(s), s.Document.Members.Keys.Single());
    }

    private static void NotSilent(string section, string material, string tipLoad, string mustMention, bool vertical = false,
        double length = 3, bool selfWeight = true)
    {
        var (path, id) = Cantilever(section, material, tipLoad, length, vertical, selfWeight);
        try
        {
            var b = DesignTools.Checks(path, barra: id).Barras.Single();
            var mentioned = (b.Verificacoes ?? []).Any(c => c.Titulo.Contains(mustMention, StringComparison.OrdinalIgnoreCase))
                || b.Notas.Any(n => n.Contains(mustMention, StringComparison.OrdinalIgnoreCase));
            Assert.True(b.Situacao != "atende" || mentioned,
                $"{section}: \"atende\" sem verificar \"{mustMention}\". Verificações: {string.Join("; ", (b.Verificacoes ?? []).Select(c => c.Titulo))}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Torção ignorada (frente Normas): W 200 com T ≈ 5,6 kN·m saía "atende 0,06".
    [Theory]
    [InlineData("W 200 x 26,6", "MR250")]
    [InlineData("U 152 x 12,2", "MR250")]
    [InlineData("Ue 200 x 75 x 25 x 3,00", "ZAR 250")]
    [InlineData("Ret 15x30", "D30 G=750 MPa")]
    public void Torcao(string section, string material) =>
        NotSilent(section, material, "\"fx\":0,\"fy\":0,\"fz\":-0.5,\"mx\":4,\"my\":0,\"mz\":0", "torç");

    // Formado a frio com KL/r > 200 (frente Normas): saía "atende 0,20".
    [Fact]
    public void Esbeltez_do_formado_a_frio() =>
        NotSilent("Ue 100 x 50 x 17 x 2,00", "ZAR 250", "\"fx\":-0.3,\"fy\":0,\"fz\":0", "esbeltez", length: 10, selfWeight: false);

    // Pilar de concreto não marcado (frente Concreto): 300 kN de compressão e só flexão simples.
    [Fact]
    public void Pilar_de_concreto_nao_marcado() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":0,\"fy\":0,\"fz\":-300", "compress", vertical: true);

    // Viga de concreto tracionada (frente Concreto): flexão simples sem a tração.
    [Fact]
    public void Viga_de_concreto_tracionada() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":30,\"fy\":0,\"fz\":-10", "tração");

    // Flexão oblíqua na viga de concreto (frente Concreto): só flexão em torno de um eixo, com nota.
    [Fact]
    public void Viga_de_concreto_em_flexao_obliqua() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":0,\"fy\":5,\"fz\":-10", "oblíqua");

    // Flecha sem limite nos critérios (frente Normas): aço sem verificação nem nota de flecha.
    [Fact]
    public void Flecha_do_aco_sem_limite() =>
        NotSilent("W 200 x 26,6", "MR250", "\"fx\":0,\"fy\":0,\"fz\":-10", "flecha");

    // Caso criado depois das combinações (frente Motor): ficava fora sem aviso.
    [Fact]
    public void Caso_fora_das_combinacoes()
    {
        var (path, _) = Cantilever("W 200 x 26,6", "MR250", "\"fx\":0,\"fy\":0,\"fz\":-0.5",
            afterCombinations: """{"tipo":"acrescentar_caso","nome":"Esquecido","natureza":"variavel"},{"tipo":"acrescentar_carga_nodal","caso":"Esquecido","nos":[TIP],"fx":0,"fy":0,"fz":-50}""");
        try
        {
            Assert.Contains(DesignTools.Checks(path).Mensagens, m => m.Codigo == "CASO_FORA_DAS_COMBINACOES");
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Ligação articulada de registro com momento na ponta (ponte OpenSees, frente Ligações): a cantoneira dupla numa
    // viga engastada no pilar saía "atende" só pela cortante, com o momento de eixo forte ignorado.
    [Fact]
    public void Articulada_com_momento_na_ponta_nao_atende()
    {
        Section Of(string designation) =>
            (ProfileCatalogs.Gerdau.TryFind(designation, out var p) ? p : throw new InvalidOperationException()).ToCoreSection();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var m = new StructuralModel();
        var top = m.AddNode(1, 0, 0, 3);
        var far = m.AddNode(2, 6, 0, 3);
        var foot = m.AddNode(3, 0, 0, 0);
        m.AddMember(new Member(1, foot, top, Of("W 250 x 73,0"), steel));
        var beam = m.AddMember(new Member(2, top, far, Of("W 460 x 52,0"), steel)); // ponta rígida: o momento chega à ligação
        m.AddSupport(Support.Fixed(foot));
        m.AddSupport(new Support(far, [true, true, true, true, false, false]));
        var load = m.AddLoadCase(new LoadCase("Q"));
        load.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20));
        m.AddCombination("ELU", (load, 1.0));
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.04, 0.035);
        m.Connections = [new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.008, 0.23, "ASTM A36"), bolts, bolts)];
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reacao-omissao-" + Guid.NewGuid().ToString("N") + ".reacao");
        ModelFile.Save(m, path);
        try
        {
            var row = ConnectionTools.Connections(path).Ligacoes.Single();
            Assert.False(row.Atende == true, "Cantoneira dupla com momento de eixo forte na ponta saiu \"atende\".");
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Cumeeira paralela ao lado menor (túnel OpenFOAM, #848): com vento ao longo da cumeeira a zona IJ da Tabela 7 dava
    // −0,20/−0,40 contra −0,56 a −0,64 no túnel. Planta 20 × 30 m, beiral 6 m, θ = 10°: a água inteira tem de levar
    // pelo menos o Ce de EG (−0,8, NBR 6123:2023, Tabela 7, h/b ≤ 1/2), com Cpi = 0.
    [Fact(Skip = EsperaVento)]
    public void Cumeeira_paralela_ao_lado_menor_nao_alivia_a_agua()
    {
        static Vector3 P(double x, double y, double z) => new(x, y, z);
        var zr = 6 + 15 * Math.Tan(10 * Math.PI / 180);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(20, 0, 0), P(20, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 30, 0), P(0, 30, 6), P(20, 30, 6), P(20, 30, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 15, zr), P(0, 30, 6), P(0, 30, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(20, 0, 0), P(20, 30, 0), P(20, 30, 6), P(20, 15, zr), P(20, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(20, 0, 6), P(20, 15, zr), P(0, 15, zr)]));
        m.SetLoadPanel(new LoadPanel(6, [P(0, 15, zr), P(20, 15, zr), P(20, 30, 6), P(0, 30, 6)]));
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0], [0]);
        var along = g.Cases.Single(c => c.Direction == 0).Case.PanelLoads;
        foreach (var roof in new[] { 5, 6 })
            Assert.True(Math.Abs(along.Single(l => l.Panel == roof).Value) >= 0.8 * g.DynamicPressure - 1e-6,
                $"Água {roof} com vento ao longo da cumeeira abaixo do Ce de EG.");
    }

    // Viga de aço só com combinação última (frente Normas): sem combinação de serviço a flecha não é verificada e a
    // barra saía "atende" sem nota; a nota FLECHA_NAO_VERIFICADA só aparecia quando havia combinação de serviço.
    [Fact(Skip = EsperaNormas)]
    public void Flecha_sem_combinacao_de_servico()
    {
        Section Of(string designation) =>
            (ProfileCatalogs.Gerdau.TryFind(designation, out var p) ? p : throw new InvalidOperationException()).ToCoreSection();
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 3);
        var b = m.AddNode(2, 6, 0, 3);
        var beam = m.AddMember(new Member(1, a, b, Of("W 460 x 52,0"), SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        var q = m.AddLoadCase(new LoadCase("Q"));
        q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10));
        m.AddCombination("ELU", (q, 1.4));
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reacao-omissao-" + Guid.NewGuid().ToString("N") + ".reacao");
        ModelFile.Save(m, path);
        try
        {
            var row = DesignTools.Checks(path, barra: 1).Barras.Single();
            Assert.True(row.Situacao != "atende" || row.Notas.Any(n => n.Contains("flecha", StringComparison.OrdinalIgnoreCase)),
                "Viga sem combinação de serviço saiu \"atende\" sem nota de flecha.");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
