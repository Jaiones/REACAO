using System.Diagnostics;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Desfazer, refazer e cópia automática num modelo grande (pórtico de 40 × 40 pilares e 10 pavimentos, 16 400 nós e
/// 47 200 barras): nada se perde e os tempos ficam impressos. Os limites são folgados para o CI com testes em paralelo.
/// </summary>
public sealed class LargeModelRecoveryTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-recover-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Frame(int n = 40, int floors = 10)
    {
        var steel = new Material("A572-50", 2e8, 78.5);
        var section = new Section("W 200 x 26,6", 3.4e-3, 2.6e-5, 3.3e-6, 6.5e-8);
        var m = new StructuralModel();
        int Id(int i, int j, int k) => 1 + i + n * (j + n * k);
        for (var k = 0; k <= floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                    m.AddNode(Id(i, j, k), 6.0 * i, 6.0 * j, 3.0 * k);
        var id = 1;
        for (var k = 0; k < floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                {
                    m.AddMember(new Member(id++, m.GetNode(Id(i, j, k)), m.GetNode(Id(i, j, k + 1)), section, steel));
                    if (i + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i + 1, j, k + 1)), section, steel));
                    if (j + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i, j + 1, k + 1)), section, steel));
                }
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
                m.AddSupport(Support.Fixed(m.GetNode(Id(i, j, 0))));
        m.AddLoadCase(new LoadCase("G"));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Undo_redo_and_recovery_after_a_crash_lose_nothing_in_a_large_model()
    {
        var s = new DocumentSession();
        var clock = Stopwatch.StartNew();
        s.OpenJson(Frame());
        output.WriteLine($"abrir: {clock.ElapsedMilliseconds} ms");
        Assert.Equal(47200, s.Document.Members.Count);
        var original = ModelFile.ToJson(s.BuildModel());

        // 30 passos: mover faixas de nós e apagar barras, como numa tarde de trabalho.
        var nodes = s.Document.Nodes.Keys.Order().ToList();
        clock.Restart();
        for (var step = 0; step < 30; step++)
        {
            if (step % 3 == 2)
                s.History.Execute(ModelEdits.DeleteMembers(s.Document.Members.Keys.Order().Skip(step * 100).Take(50).ToList()));
            else
                s.History.Execute(ModelEdits.MoveNodes(nodes.Skip(step * 500).Take(500).ToList(), 0, 0, 0.1));
        }

        output.WriteLine($"30 edições: {clock.ElapsedMilliseconds} ms");
        var edited = ModelFile.ToJson(s.BuildModel());

        // Queda: a cópia automática é gravada como o programa faz, e uma sessão nova a recupera.
        var copy = Path.Combine(_dir, "sem-nome.reacao");
        clock.Restart();
        DocumentSession.WriteSafely(copy, ModelFile.ToJson(s.BuildModel()));
        var autosave = clock.ElapsedMilliseconds;
        var recovered = new DocumentSession();
        clock.Restart();
        recovered.OpenRecovered(File.ReadAllText(copy));
        output.WriteLine($"cópia automática: {autosave} ms ({new FileInfo(copy).Length / 1_048_576.0:0.0} MB); recuperar: {clock.ElapsedMilliseconds} ms");
        Assert.Equal(edited, ModelFile.ToJson(recovered.BuildModel()));
        Assert.True(recovered.IsDirty); // fechar sem salvar pergunta antes
        Assert.Null(recovered.FilePath);

        // Desfazer tudo volta ao modelo aberto; refazer tudo volta ao editado.
        clock.Restart();
        var undone = 0;
        while (s.History.Undo())
            undone++;
        var undo = clock.ElapsedMilliseconds;
        Assert.Equal(30, undone);
        Assert.Equal(original, ModelFile.ToJson(s.BuildModel()));
        clock.Restart();
        while (s.History.Redo())
        {
        }

        output.WriteLine($"desfazer 30: {undo} ms; refazer 30: {clock.ElapsedMilliseconds} ms");
        Assert.Equal(edited, ModelFile.ToJson(s.BuildModel()));
        Assert.True(undo < 10_000, $"desfazer 30 passos: {undo} ms");
    }
}
