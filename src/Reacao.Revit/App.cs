using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace Reacao.Revit;

/// <summary>Entrada do add-in avulso. Dentro de outro add-in ela não é usada: basta <see cref="ReacaoRibbon.AddTo"/>.</summary>
public sealed class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        ReacaoRibbon.AddTo(application.CreateRibbonPanel("Reação"), application.ActiveAddInId);
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
}

/// <summary>Botões do Reação, para o painel deste add-in ou o de outro que use esta biblioteca (ADR 0180).</summary>
public static class ReacaoRibbon
{
    /// <param name="panel">Painel que recebe os botões.</param>
    /// <param name="addIn">Identificação do add-in que chama (<c>application.ActiveAddInId</c>); sem ela a tabela de ferros da folha não se refaz sozinha.</param>
    /// <returns>Os botões criados, para quem chama pôr os ícones dele.</returns>
    public static IReadOnlyList<PushButton> AddTo(RibbonPanel panel, AddInId? addIn = null)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (addIn is not null)
            SheetTables.Register(addIn);
        var path = typeof(ReacaoRibbon).Assembly.Location;
        var send = (PushButton)panel.AddItem(new PushButtonData("ReacaoSend", "Enviar ao\nReação", path, typeof(SendCommand).FullName)
        {
            ToolTip = "Grava pilares, vigas, contraventamentos, níveis, eixos e apoios num pacote. No Reação, abra com Arquivo > Importar do Revit.",
        });
        var receive = (PushButton)panel.AddItem(new PushButtonData("ReacaoReceive", "Receber do\nReação", path, typeof(ReceiveCommand).FullName)
        {
            ToolTip = "Lê o pacote gravado por Arquivo > Exportar para o Revit, mostra o que muda e cria ou atualiza as barras. Nada é apagado.",
        });
        var sheet = (PushButton)panel.AddItem(new PushButtonData("ReacaoColumnSheet", "Folha de\narmação", path, typeof(ColumnSheetCommand).FullName)
        {
            ToolTip = "Cria a folha de armação dos pilares, vigas e fundações selecionados: vistas, seção, detalhes de dobra, faixas de estribo, cotas e tabela de ferros, que acompanham a armadura.",
        });
        var form = (PushButton)panel.AddItem(new PushButtonData("ReacaoFormSheet", "Planta de\nforma", path, typeof(FormSheetCommand).FullName)
        {
            ToolTip = "Cria a planta de forma dos pavimentos das peças selecionadas ou, sem seleção, de todos: vigas, pilares e lajes com nome e seção, cotas e as tabelas de vigas e pilares. Com uma fundação selecionada, ou sem seleção, cria também a planta de locação das fundações.",
        });
        var steel = (PushButton)panel.AddItem(new PushButtonData("ReacaoSteelSheet", "Folhas\nde aço", path, typeof(SteelSheetCommand).FullName)
        {
            ToolTip = "Cria as folhas da estrutura metálica que veio do Reação: locação dos pilares, planta de cobertura, elevações, treliças, vista 3D e lista de peças com peso.",
        });
        return [send, receive, sheet, form, steel];
    }
}
