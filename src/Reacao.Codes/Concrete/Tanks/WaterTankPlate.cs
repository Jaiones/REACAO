using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Concrete.Tanks;

/// <summary>Armadura de uma face da placa, m²/m, e a maior abertura de fissura de serviço das duas direções, m.</summary>
public sealed record TankPlateFace(double AsX, double AsY, double Wk);

/// <summary>Armaduras das duas faces da placa do reservatório (inferior = face de mx, my &gt; 0).</summary>
public sealed record TankPlateSteel(TankPlateFace Bottom, TankPlateFace Top);

/// <summary>
/// Placa de reservatório (parede curta, que trabalha nas duas direções, ou fundo) a partir dos momentos do modelo de
/// cascas sob a pressão hidrostática (<c>LoadCase.AddHydrostatic</c>), por metro: Wood-Armer em cada face (14.7) e
/// em cada direção a armadura do ELU aumentada até wk ≤ limite de estanqueidade (13.4.2), como em
/// <see cref="WaterTankWall.Steel"/>. A camada de Y fica por dentro da de X (d − φ).
/// shortcut: a abertura usa o momento de Wood-Armer de serviço em vez das tensões principais; ver a placa inteira quando
/// houver exemplo resolvido de reservatório para comparar.
/// </summary>
public static class WaterTankPlate
{
    /// <param name="service">mx, my, mxy de serviço (quase permanente ou frequente, conforme o critério), kN·m/m.</param>
    /// <param name="ultimate">mx, my, mxy da combinação última, kN·m/m.</param>
    /// <param name="d">Altura útil da camada externa (X), m.</param>
    public static TankPlateSteel Steel((double Mx, double My, double Mxy) service, (double Mx, double My, double Mxy) ultimate,
        double t, double d, double diameter, ConcreteDesignParameters concrete, double crackLimit = WaterTankWall.DefaultCrackLimit)
    {
        var s = WoodArmer.Moments(service.Mx, service.My, service.Mxy);
        var u = WoodArmer.Moments(ultimate.Mx, ultimate.My, ultimate.Mxy);
        TankPlateFace Face(double sx, double sy, double ux, double uy)
        {
            var x = Layer(Math.Abs(sx), Math.Abs(ux), d);
            var y = Layer(Math.Abs(sy), Math.Abs(uy), d - diameter);
            return new TankPlateFace(x.As, y.As, Math.Max(x.Wk, y.Wk));
        }

        (double As, double Wk) Layer(double ms, double mu, double dd) =>
            ms == 0 && mu == 0 ? (0, 0) : WaterTankWall.Steel(ms, t, dd, diameter, concrete, crackLimit, mu) is var r ? (r.As, r.Wk) : default;

        return new TankPlateSteel(Face(s.BottomX, s.BottomY, u.BottomX, u.BottomY), Face(s.TopX, s.TopY, u.TopX, u.TopY));
    }
}
