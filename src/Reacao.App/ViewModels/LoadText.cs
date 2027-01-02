using Reacao.App.Localization;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels;

/// <summary>Texto curto de uma carga do núcleo para listas ("Barra 3 · uniforme qZ −5 kN/m"), em kN e m.</summary>
public static class LoadText
{
    public static string Describe(object load, Localizer l) => load switch
    {
        PlatePressure { Source: { } s } => s,
        PanelLoad { Source: { } s } => s,
        PlateLineLoad { Source: { } s } => s,
        MemberUniformLoad { Source: { } s } => s,
        MemberDistributedLoad { Source: { } s } => s,
        _ => null,
    } is { } source ? $"{Plain(load, l)} · {source.Name}" : Plain(load, l);

    private static string Plain(object load, Localizer l)
    {
        var c = l.Culture;
        string N(double v) => v.ToString("0.###", c);
        // Eixo da carga: maiúsculo nos globais, minúsculo nos locais da barra.
        string Dir(LoadDirection d) => d.ToString() is var s && s.StartsWith("Global", StringComparison.Ordinal) ? s[6..] : s[5..].ToLowerInvariant();
        string Components(params (string Name, double Value)[] parts) =>
            string.Join(" · ", parts.Where(p => p.Value != 0).Select(p => $"{p.Name} {N(p.Value)}"));

        return load switch
        {
            NodalLoad n => l.Format("loadText.nodal", n.Node.Id,
                Components(("Fx", n.Fx), ("Fy", n.Fy), ("Fz", n.Fz), ("Mx", n.Mx), ("My", n.My), ("Mz", n.Mz))),
            SupportDisplacement s => l.Format("loadText.prescribed", s.Node.Id,
                Components(("Ux", s.Ux * 1000), ("Uy", s.Uy * 1000), ("Uz", s.Uz * 1000)), Components(("Rx", s.Rx), ("Ry", s.Ry), ("Rz", s.Rz))),
            MemberUniformLoad u => l.Format("loadText.uniform", u.Member.Id, Dir(u.Direction), N(u.Value)),
            MemberDistributedLoad t => l.Format("loadText.trapezoidal", t.Member.Id, Dir(t.Direction), N(t.StartValue), N(t.EndValue)),
            MemberPointLoad p => l.Format("loadText.point", p.Member.Id, Dir(p.Direction), N(p.Value), N(p.Position)),
            MemberPointMoment m => l.Format("loadText.moment", m.Member.Id, Dir(m.Direction), N(m.Value), N(m.Position)),
            MemberTemperatureLoad t => l.Format("loadText.temperature", t.Member.Id, N(t.Uniform)),
            MemberElongation e => l.Format("loadText.elongation", e.Member.Id, N(e.Value * 1000)),
            ShellPressure sp => l.Format("loadText.shellPressure", sp.Shell.Id, N(sp.Value), sp.Direction == ShellLoadDirection.LocalZ ? "z" : "Z"),
            PanelLoad pl => l.Format("loadText.panel", pl.Panel, N(pl.Value)),
            PlatePressure { Gradient: { } g } pp => l.Format("loadText.plateEarth", pp.Plate, N(Math.Abs(g)), N(pp.Surface ?? 0), N(Math.Abs(pp.Value)), g < 0 ? "−z" : "+z"),
            PlatePressure pp => l.Format("loadText.platePressure", pp.Plate, N(pp.Value), pp.Direction == ShellLoadDirection.LocalZ ? "z" : "Z"),
            PlateLineLoad pl => l.Format("loadText.plateLine", pl.Plate, N(pl.Value), N(pl.Length)),
            StairLoad sl => l.Format("loadText.stair", sl.Stair, Components(("g ×", sl.Dead), ("q ×", sl.Live))),
            ShellTemperature st => l.Format("loadText.shellTemperature", st.Shell.Id, N(st.Uniform), N(st.Gradient)),
            ShellPointLoad sp => l.Format("loadText.shellPoint", sp.Shell.Id, Components(("Fx", sp.Force.X), ("Fy", sp.Force.Y), ("Fz", sp.Force.Z))),
            ShellEdgeLoad se => l.Format("loadText.shellEdge", se.Shell.Id, se.Edge + 1, Components(("qx", se.Force.X), ("qy", se.Force.Y), ("qz", se.Force.Z))),
            SolidFaceLoad sf => l.Format("loadText.solidFace", sf.Solid.Id, sf.Face + 1, Components(("tx", sf.Traction.X), ("ty", sf.Traction.Y), ("tz", sf.Traction.Z))),
            // Carga nova sem texto próprio: nunca o nome da classe na tela.
            _ => l["loadText.other"],
        };
    }
}
