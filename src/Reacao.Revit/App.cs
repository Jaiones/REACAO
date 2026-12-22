using System.Reflection;
using Autodesk.Revit.UI;

namespace Reacao.Revit;

/// <summary>Entrada do add-in: painel "Reação" na aba Suplementos, com os dois comandos.</summary>
public sealed class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        var panel = application.CreateRibbonPanel("Reação");
        var path = Assembly.GetExecutingAssembly().Location;
        panel.AddItem(new PushButtonData("ReacaoSend", "Enviar ao\nReação", path, typeof(SendCommand).FullName)
        {
            ToolTip = "Grava pilares, vigas, contraventamentos, níveis, eixos e apoios num pacote. No Reação, abra com Arquivo > Importar do Revit.",
        });
        panel.AddItem(new PushButtonData("ReacaoReceive", "Receber do\nReação", path, typeof(ReceiveCommand).FullName)
        {
            ToolTip = "Lê o pacote gravado por Arquivo > Exportar para o Revit, mostra o que muda e cria ou atualiza as barras. Nada é apagado.",
        });
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;
}
