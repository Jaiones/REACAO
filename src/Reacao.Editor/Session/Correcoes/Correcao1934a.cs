using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1934a => new(1934, 73, BeamsEndingAtColumns, "vigas de concreto com grampos no pilar de extremidade: verifique de novo e refaça as barras (o grampo contava com o braço das barras de baixo, e ele fica acima delas)");
}
