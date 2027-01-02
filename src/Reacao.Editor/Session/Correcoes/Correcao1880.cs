namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1880 => new(1880, 71, RaisedWindPanels, "platibanda no vento: gere o vento de novo e verifique (perto das pontas a força cresce até 2,1 a 3,4 contra 1,2 no meio, EN 1991-1-4:2005, Tabela 7.9; antes era uniforme)");
}
