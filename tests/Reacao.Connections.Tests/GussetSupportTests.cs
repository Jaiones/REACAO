using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Barra I de apoio sob a cartela de contravento (limitação da ADR 0165: verificação local do apoio).</summary>
public class GussetSupportTests
{
    private sealed class Axial(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new SectionForces(0, n, 0, 0, 0, 0, 0), new SectionForces(1, n, 0, 0, 0, 0, 0)]
                : [new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// Cartela soldada na mesa do apoio, no plano da alma, na ponta da barra (o nó do pórtico de BracingDesignTests.Frame):
    /// a componente da diagonal normal à mesa (−100 kN, comprimida) entra na alma pela solda. Conta fechada da NBR 8800:2024,
    /// 5.7.3.2-b): F_Rd = 1,10·(2,5k + ℓ_n)·f_y·t_w/γ_a1, com k = t_f + r e ℓ_n = comprimento da solda da cartela.
    /// </summary>
    [Fact]
    public void Alma_do_apoio_sob_a_cartela_em_conta_fechada()
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(ProfileShape.Angle, 60, 80, "b"));
        var c = Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference()).Connections.OfType<GenericConnection>(), x => x.SupportedMember == 3);
        model.Connections = [c];
        var support = model.Members.First(m => m.Id == c.SupportingMember);
        var trail = ConnectionChecks.Run(model, new Axial(-100)).Single().Trail!;
        var web = trail.All().SingleOrDefault(s => s.Title == $"Alma da barra {support.Id} sob a cartela");
        Assert.NotNull(web);
        var yielding = web.All().Single(s => s.Title == "Escoamento local da alma");
        var (tf, tw, r) = (ConnectionChecks.Dimension(support, "tf")!.Value, ConnectionChecks.Dimension(support, "tw")!.Value, ConnectionChecks.Dimension(support, "r") ?? 0);
        var ln = c.Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember && w.Target == support.Id).Weld.Length;
        Assert.Equal(1.10 * (2.5 * (tf + r) + ln) * 250e3 * tw / 1.10, yielding.Value, 3);
        Assert.Contains(web.All(), s => s.Title == "Enrugamento da alma");
        // Componente normal à mesa: a diagonal (6, 0, −4) saindo do nó, contra o eixo do apoio.
        var dir = new Vector3(6, 0, -4).Normalized();
        var axis = BracingTemplates.Away(support, c.Node);
        var across = (dir - axis * Vector3.Dot(dir, axis)).Length;
        Assert.Equal(100 * across / yielding.Value, yielding.Verdict!.Utilization, 6);
    }
}
