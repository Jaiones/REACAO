using System.Security.Cryptography;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// IFC estrutural gravado por outros programas (RFEM, ETABS, SAP2000, Karamba, Constructivity, Bonsai, IfcTruss),
/// achados em repositórios públicos. Os repositórios não declaram licença que deixe copiar os arquivos para o nosso,
/// então cada teste baixa o arquivo de um commit fixo e confere o SHA-256; sem rede, o teste é pulado.
/// As contas de conferência são de equilíbrio (soma das reações = carga aplicada), feitas à mão com os dados do arquivo.
/// </summary>
public class IfcOtherProgramsTests
{
    private const string Raw = "https://raw.githubusercontent.com/";
    private const string AnalysisModels = Raw + "IfcOpenShell/analysis-models/b88c081abe3cab06f6b5eea9fc763f5114f9b6a7/ifcFiles/";
    private const string Mechanics = Raw + "brunopostle/ifc_structural_mechanics/44701ebc5e0e3f90605c0e656633e1cf70c867fa/examples/";
    private const string Karamba = Raw + "jmirtsch/GeometryGym/1ccea65ebbaed90c20124dd2f24e82b3a3aebc54/Grasshopper/KarambaToIFC/";

    private static async Task<IfcImportResult> Import(string url, string sha256) => IfcImporter.Import(await Text(url, sha256));

    private static async Task<string> Text(string url, string sha256)
    {
        var cache = Path.Combine(Path.GetTempPath(), "reacao-ifc", sha256 + ".ifc");
        if (!File.Exists(cache))
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                var bytes = await http.GetByteArrayAsync(url, TestContext.Current.CancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                await File.WriteAllBytesAsync(cache, bytes, TestContext.Current.CancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                Assert.Skip($"Sem acesso ao arquivo de exemplo: {e.Message}");
            }
        }

        var data = await File.ReadAllBytesAsync(cache, TestContext.Current.CancellationToken);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(data)));
        return System.Text.Encoding.UTF8.GetString(data);
    }

    /// <summary>Soma das reações de cada caso, em kN.</summary>
    private static Dictionary<string, (double X, double Y, double Z)> Reactions(StructuralModel model)
    {
        var run = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(run.Messages, m => m.Severity == MessageSeverity.Error);
        return run.States.Where(s => s.State is not null && model.LoadCases.Any(c => c.Name == s.Name)).ToDictionary(s => s.Name, s =>
        {
            var (x, y, z) = (0.0, 0.0, 0.0);
            foreach (var support in run.Model!.Supports)
            {
                var r = s.State!.Reaction(support.Node.Id);
                (x, y, z) = (x + r.Fx, y + r.Fy, z + r.Fz);
            }

            return (x, y, z);
        });
    }

    /// <summary>
    /// Pórtico de concreto 12 × 5 m com duas lajes, gravado pelo Bonsai e o mesmo modelo gravado pelo RFEM. O RFEM põe
    /// tudo num posicionamento com Z para baixo (eixo (0, 0, −1)) e a laje sem posicionamento próprio: lida pelo do
    /// modelo analítico, e as cargas "globais" no sistema dele.
    /// </summary>
    [Theory]
    [InlineData("bonsai/bonsai_frame_3d.ifc", "94294cd15762359fcf1e73fb6a924234ce345c9e7bae03c3258b180e0bbe9412")]
    [InlineData("rfem/bonsai_frame_3d_rfem.ifc", "b59838640aa745276ac5cb9d4ca2eb33554e48ebd9099956874b45921abc80af")]
    public async Task Portico_com_lajes_do_Bonsai_e_do_RFEM(string file, string sha256)
    {
        var model = (await Import(Mechanics + file, sha256)).Model;
        Assert.Equal((12, 13, 6, 2), (model.Nodes.Count, model.Members.Count, model.Supports.Count, model.Plates.Count));
        Assert.All(model.Plates, p => Assert.All(p.Outline, v => Assert.Equal(3.5, v.Z, 1e-6)));
        Assert.All(model.Members, m => Assert.InRange(Math.Min(m.Start.Z, m.End.Z), -1e-6, 3.5 + 1e-6));

        var r = Reactions(model);
        // Q: 3 kN/m² nas duas lajes de 6 × 5 m = 90 kN para baixo. Wx: 2 barras de 3,5 m com 2 kN/m = 14 kN em −X.
        Assert.Equal(90, r["Q"].Z, 1e-6);
        Assert.Equal(-14, r["Wx"].X, 1e-6);
        if (r.TryGetValue("G", out var g))
        {
            // Peso próprio (só o Bonsai marca): pilares 6 × 0,16 m² × 3,5 m, vigas 0,15 m² × (4 × 6 + 3 × 5) m e lajes
            // 2 × 6 × 5 × 0,2 m = 21,21 m³ × 24,52 kN/m³ (2500 kg/m³).
            Assert.Equal(21.21 * 2500 * 9.80665e-3, g.Z, 1);
        }
    }

    /// <summary>Viga de 4 m do ETABS 2015: força pontual de 20 kN numa ação de ponto sobre a barra, dentro de um grupo de carga.</summary>
    [Fact]
    public async Task Viga_do_ETABS_com_forca_no_vao()
    {
        var model = (await Import(AnalysisModels + "beam_01.ifc", "346685142c99c83ad42b74baad07388af13aa3200d11143bb0859c3b3fbfd33b")).Model;
        var beam = Assert.Single(model.Members);
        Assert.Equal(4, beam.Length, 1e-9);
        Assert.Single(model.LoadCases.Single(c => c.Name == "Dead").PointLoads);

        // Peso próprio 0,30 × 0,30 m × 4 m × 24,52 kN/m³ + 20 kN.
        Assert.Equal(0.09 * 4 * 2500 * 9.80665e-3 + 20, Reactions(model)["Dead"].Z, 1e-2);
    }

    /// <summary>Pórtico W10X30 do Constructivity: carga distribuída num trecho da viga.</summary>
    [Fact]
    public async Task Portico_do_Constructivity()
    {
        var model = (await Import(AnalysisModels + "portal_01.ifc", "bcfed6e35b4af2ea805ce8c868a5554005c1e0ee7966405bf5066be0dcfe37a5")).Model;
        Assert.Equal((4, 3, 2), (model.Nodes.Count, model.Members.Count, model.Supports.Count));
        var load = Assert.Single(model.LoadCases.Single(c => c.Name == "Structural Load Case #1").DistributedLoads);
        var expected = -(load.StartValue + load.EndValue) / 2 * ((load.EndPosition ?? load.Member.Length) - load.StartPosition);
        Assert.Equal(expected, Reactions(model)["Structural Load Case #1"].Z, 1e-6);
    }

    /// <summary>Treliça do Karamba (Grasshopper): 100 kN num nó; o arquivo traz a massa específica 1000 vezes menor.</summary>
    [Fact]
    public async Task Trelica_do_Karamba()
    {
        var import = await Import(Karamba + "truss.ifc", "31b3764956fd4aefb53d10510a4ef8124cd5c1c34ed54b77300050a9cdff6d6b");
        Assert.Contains(import.Warnings, w => w.Contains("massa específica", StringComparison.Ordinal) && w.Contains("multiplicada por 1000", StringComparison.Ordinal));
        Assert.All(import.Model.Members, m => Assert.Equal(MemberBehavior.Truss, m.Behavior));
        Assert.Equal(-100, Reactions(import.Model)["LC[1]"].Y, 1e-6);
    }

    /// <summary>
    /// Grelha do IfcOpenShell: as vigas principais passam pelos nós das secundárias sem ser divididas. Dividida (o que a
    /// tela oferece ao importar), calcula, e o peso próprio inteiro chega aos apoios.
    /// </summary>
    [Fact]
    public async Task Grelha_dividida_nos_nos_calcula()
    {
        var import = await Import(AnalysisModels + "grid_of_beams.ifc", "6154f56264a3d136fb66dd9cfa56ec2a4f6cc359d3b525da5409ec23ded49de0");
        var model = import.Model;
        var weight = model.Members.Sum(m => m.Section.Area * m.Length * m.Material.UnitWeight);
        var split = Reacao.Core.Meshing.PanelMesher.SplitMembersAtNodes(model, IfcImporter.OnAxis);
        Assert.NotEmpty(split);
        Assert.Equal(weight, model.Members.Sum(m => m.Section.Area * m.Length * m.Material.UnitWeight), weight * 1e-9);
        Assert.Equal(weight, Reactions(model)["Dead"].Z, weight * 1e-6);
    }

    /// <summary>Ao importar pela aba Arquivo, a tela pergunta se divide; com sim, as barras chegam divididas.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Importar_a_grelha_pergunta_se_divide(bool split)
    {
        var text = await Text(AnalysisModels + "grid_of_beams.ifc", "6154f56264a3d136fb66dd9cfa56ec2a4f6cc359d3b525da5409ec23ded49de0");
        var dir = Directory.CreateTempSubdirectory("reacao-ifc-grid-").FullName;
        try
        {
            var path = Path.Combine(dir, "grelha.ifc");
            await File.WriteAllTextAsync(path, text, TestContext.Current.CancellationToken);
            using var shell = new Shell();
            var dialogs = new FakeDialogs();
            (shell.Vm.Dialogs, shell.Vm.Files) = (dialogs, dialogs);
            dialogs.YesNo.Enqueue(split);
            await shell.Vm.ImportModelAsync("ifc", path);

            Assert.Empty(dialogs.Errors);
            Assert.Contains("dividi-las", Assert.Single(dialogs.Questions), StringComparison.Ordinal);
            Assert.Equal(split, shell.Vm.Session.Document.Members.Count > IfcImporter.Import(text).Model.Members.Count);
            Assert.Equal(split, shell.Vm.Message.Contains("dividida(s)", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Arquivos que abrem, mas com defeito no próprio arquivo: o leitor avisa em vez de falhar calado.
    /// SAP2000 20: unidade de força por comprimento declarada em kN/mm, o que dá cargas de 10⁵ kN/m.
    /// BlenderBIM: objetivos sem data (antes a leitura parava sem explicar). Grelha: vigas com nós no meio do vão.
    /// </summary>
    [Fact]
    public async Task Arquivos_com_defeito_abrem_com_aviso()
    {
        var sap = await Import(Raw + "FouadAmin/BIMgo-GP/9c3424582cfb88facda040302dcc3ec7337c53e6/IFCSamples/NEWSAP_Strsmall.ifc", "c5939f7c6cdf6239f97f1211979b25db6e2b5c87f10828eb32d7fe4df1ff076c");
        Assert.Equal((12, 16, 2), (sap.Model.Nodes.Count, sap.Model.Members.Count, sap.Model.Plates.Count));
        // 10⁵ kN/m: o aviso sugere ×0,001 (a carga de 100 kN/m), sem mudar o valor lido.
        Assert.Contains(sap.Warnings, w => w.Contains("multiplicada por 0,001", StringComparison.Ordinal) && w.Contains("força por comprimento", StringComparison.Ordinal));
        Assert.Contains(sap.Model.LoadCases.SelectMany(c => c.UniformLoads), l => Math.Abs(l.Value) > 1e4);

        var cantilever = await Import(AnalysisModels + "cantilever_01.ifc", "169946b1bf694085f7f20176173fb5f22f3af625f64db51a9017d985a93cbe68");
        Assert.Single(cantilever.Model.Members);

        var grid = await Import(AnalysisModels + "grid_of_beams.ifc", "6154f56264a3d136fb66dd9cfa56ec2a4f6cc359d3b525da5409ec23ded49de0");
        Assert.Contains(grid.Warnings, w => w.Contains("fora do nó", StringComparison.Ordinal));
        Assert.True(grid.NodesOnMembers > 0);
        Assert.Contains(grid.Warnings, w => w.Contains("sem dividi-las", StringComparison.Ordinal));

        var truss = await Import(Raw + "IfcTruss/IfcTruss/dbf2aad69f7c523a23cff338d419ee7145cc49fa/nbs/00_General/tutorial.ifc", "8353d0af38ab53d8940f6340d5535fd6b8a8d902d2cea509d94dbfe166706209");
        Assert.Equal(3, truss.Model.Members.Count);
    }
}
