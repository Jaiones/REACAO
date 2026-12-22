using Autodesk.Revit.UI;

namespace Reacao.Revit;

/// <summary>Entrada do add-in avulso. Dentro de outro add-in ela não é usada: basta <see cref="ReacaoRibbon.AddTo"/>.</summary>
public sealed class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        ReacaoRibbon.AddTo(application.CreateRibbonPanel("Reação"));
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
}

/// <summary>Botões do Reação, para o painel deste add-in ou o de outro que use esta biblioteca (ADR 0180).</summary>
public static class ReacaoRibbon
{
    /// <returns>Os botões criados, para quem chama pôr os ícones dele.</returns>
    public static IReadOnlyList<PushButton> AddTo(RibbonPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var path = typeof(ReacaoRibbon).Assembly.Location;
        var send = (PushButton)panel.AddItem(new PushButtonData("ReacaoSend", "Enviar ao\nReação", path, typeof(SendCommand).FullName)
        {
            ToolTip = "Grava pilares, vigas, contraventamentos, níveis, eixos e apoios num pacote. No Reação, abra com Arquivo > Importar do Revit.",
        });
        var receive = (PushButton)panel.AddItem(new PushButtonData("ReacaoReceive", "Receber do\nReação", path, typeof(ReceiveCommand).FullName)
        {
            ToolTip = "Lê o pacote gravado por Arquivo > Exportar para o Revit, mostra o que muda e cria ou atualiza as barras. Nada é apagado.",
        });
        var sheet = (PushButton)panel.AddItem(new PushButtonData("ReacaoColumnSheet", "Folha do\npilar", path, typeof(ColumnSheetCommand).FullName)
        {
            ToolTip = "Cria a folha de armação dos pilares selecionados: seção, estribos desdobrados, vistas H e B, comprimentos, faixas de estribo e níveis.",
        });
        return [send, receive, sheet];
    }
}
