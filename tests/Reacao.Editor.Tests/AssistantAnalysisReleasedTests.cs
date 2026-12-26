using System.Runtime.CompilerServices;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public class AssistantAnalysisReleasedTests
{
    // O último cálculo lido pelo assistente ou pela revisão do modelo ficava na memória com outro projeto já aberto.
    [Fact]
    public void O_calculo_guardado_sai_da_memoria_com_o_documento()
    {
        var result = Read();
        for (var i = 0; i < 50 && Alive(result); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(Alive(result));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Alive(WeakReference<ResultSet> result) => result.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<ResultSet> Read()
    {
        var document = new ModelDocument();
        var result = AssistantReports.Analyze(document);
        Assert.Same(result, AssistantReports.Analyze(document));
        return new(result);
    }
}
