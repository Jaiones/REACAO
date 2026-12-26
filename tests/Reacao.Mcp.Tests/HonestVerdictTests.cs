using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Editor.Scene;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O assistente não diz "atende" quando o resultado é pendência ou não verificado (pedido do coordenador, 26/12). Nós de
/// tubo em vários planos com tipos misturados ficam pendentes desde o #1331: as barras da treliça espacial atendem, mas a
/// leitura das verificações e a revisão precisam dizer que esses nós não foram verificados.
/// </summary>
[Collection(nameof(AnalysisCacheTests))]
public sealed class HonestVerdictTests
{
    [Fact]
    public void Trelica_espacial_com_barras_atendendo_diz_que_os_nos_em_varios_planos_ficam_pendentes()
    {
        var s = new DocumentSession();
        static Reacao.Core.Model.Section Tube(string name) => ProfileCatalogs.FindAll(name).First().ToCoreSection();
        // a treliça da galeria da tela (SpaceTrussGalleryTests), menor: 4 × 4 módulos de 2 m, 1,5 m de altura
        Assert.True(s.History.Execute(GeneratorEdits.SpaceTruss(new Vec3(0, 0, 0), 4, 4, 2, 1.5,
            Tube("Tubo Ø 88,90 x 4,75"), Tube("Tubo Ø 60,30 x 3,00"), SteelGrades.Find("A572-50")!.ToCoreMaterial(), 0.15, 0.25)));
        Assert.True(Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"gerar_combinacoes"}]""")).Apply(s.History, [0]));

        var checks = AssistantReports.Checks(s.Document, "treliça");
        Assert.Contains(checks.Fora!, f => f.Contains("vários planos", StringComparison.Ordinal) && f.Contains("nunca diga que atendem", StringComparison.Ordinal));
        // com as ligações geradas, o nó em vários planos sai "não verificada" com o motivo, e não "não atende" nem "atende"
        Assert.True(Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"gerar_ligacoes"}]""")).Apply(s.History, [0]));
        var joints = AssistantReports.Connections(s.Document, "treliça").Ligacoes;
        Assert.Contains(joints, j => j.Situacao == "não verificada" && j.Problema?.Contains("vários planos", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(joints, j => j.Situacao == "atende" && j.Problema is not null);
        var review = AssistantReports.Review(s.Document, "treliça");
        Assert.False(review.Limpo);
        Assert.Contains(review.VerificacoesOmitidas.Fora, f => f.Contains("vários planos", StringComparison.Ordinal));
    }
}
