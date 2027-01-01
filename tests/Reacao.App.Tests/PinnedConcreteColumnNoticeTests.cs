using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Casa lançada do zero pela tela (01/01/2027): o apoio padrão é rótula, e pilar de concreto assim calcula a sapata só com a
// normal sem ninguém dizer. O padrão fica; ao calcular, a mensagem avisa quantos pilares estão assim.
public sealed class PinnedConcreteColumnNoticeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData(SupportType.Pinned, true)]
    [InlineData(SupportType.Fixed, false)]
    public async Task Concrete_frame_on_pinned_supports_is_reported_after_the_analysis(SupportType type, bool warned)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        var h = vm.Session.History;
        var sec = new Section("20x30", 0.06, 4.5e-4, 2e-4, 3e-4) { Bounds = new(-0.1, 0.1, -0.15, 0.15) };
        var c25 = new Material("C25", 28e6, 25, 11.7e6);
        Vec3[] corners = [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)];
        for (var i = 0; i < 4; i++)
        {
            var (p, q) = (corners[i], corners[(i + 1) % 4]);
            h.Execute(DrawEdits.AddMember(p, new Vec3(p.X, p.Y, 3), sec, c25, role: MemberRole.Column));
            h.Execute(DrawEdits.AddMember(new Vec3(p.X, p.Y, 3), new Vec3(q.X, q.Y, 3), sec, c25, role: MemberRole.Beam));
        }

        var bases = vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id).ToList();
        h.Execute(DrawEdits.SetSupports(bases, type));

        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);
        Assert.Equal(warned, vm.Message.Contains("4 pilar(es) de concreto em apoio rotulado", StringComparison.Ordinal));
    }
}
