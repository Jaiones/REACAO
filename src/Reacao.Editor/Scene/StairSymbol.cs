using Reacao.Core.Model;

namespace Reacao.Editor.Scene;

/// <summary>Símbolo da escada: contorno, linhas dos espelhos e a linha de subida (do pé à chegada), na cota de cada degrau.</summary>
public sealed record StairSymbol(int Id, IReadOnlyList<Vec3> Outline, IReadOnlyList<(Vec3 A, Vec3 B)> Lines, Vec3 From, Vec3 To)
{
    public static StairSymbol Of(StairRun s)
    {
        var u = new Vec3((s.End.X - s.Start.X) / s.Span, (s.End.Y - s.Start.Y) / s.Span, 0);
        var v = new Vec3(-u.Y, u.X, 0) * (s.Width / 2);
        Vec3 At(double x, double z, int side) => new Vec3(s.Start.X, s.Start.Y, z) + u * x + v * side;
        var lines = Enumerable.Range(0, s.Risers).Select(i => (X: s.StartLanding + i * s.Tread, Z: s.Start.Z + (i + 1) * s.Riser))
            .Select(p => (At(p.X, p.Z, -1), At(p.X, p.Z, 1))).ToList();
        return new(s.Id, [At(0, s.Start.Z, -1), At(s.Span, s.End.Z, -1), At(s.Span, s.End.Z, 1), At(0, s.Start.Z, 1)], lines,
            At(s.StartLanding / 2, s.Start.Z, 0), At(s.Span - s.EndLanding / 2, s.End.Z, 0));
    }

    /// <summary>
    /// Lances que a planta da cota mostra: os que chegam a ela e os que saem dela até o piso seguinte (o segundo lance da
    /// escada em U começa no meio do pé-direito).
    /// </summary>
    public static IEnumerable<StairRun> InPlan(IEnumerable<StairRun> stairs, double z, double? next) =>
        stairs.Where(s => Math.Abs(s.End.Z - z) < Gap || s.Start.Z > z - Gap && s.Start.Z < (next ?? z + 2.5) - Gap);

    private const double Gap = 0.35;
}
