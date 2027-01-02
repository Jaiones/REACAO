namespace Reacao.Core.Model;

/// <summary>
/// Nível das correções contra a segurança (ADR 0274): o nível N quer dizer "tem as N primeiras correções" da lista da
/// Interface B (defeitos que deixavam passar uma peça que não passa). O arquivo guarda o nível com que o projeto foi
/// conferido (<see cref="StructuralModel.SavedFixLevel"/>); abaixo do atual, a tela avisa o que refazer.
/// </summary>
public static class SafetyFixLevel
{
    /// <summary>Nível atual: 199 correções (#1029 ao #1322, depois #1319, duas do #1348, o #1387, três do #1356, o #1365, o #1313, o #1405, o #1419, o #1420, o #1331, o #1416, o #1372, o #1379, o #1423, o #1443, o #1447, o #1448, quatro do #1446, o #1455, o #1457, o #1460, o #1460, o #1466, o #1468, o #1473, o #1474, o #1471, o #1479, o #1477, o #1479, o #1483, o #1481, o #1482, o #1485, o #1486, o #1489, o #1490, o #1492, o #1499, duas do #1496, o #1503, o #1518, o #1520, o #1522, o #1524, o #1526, o #1527, o #1530, o #1532, o #1533, o #1534, o #1537, o #1539, duas do #1540, o #1541, o #1549, o #1550, o #1552, o #1566, o #1569, o #1570, o #1572, o #1573, o #1578, três do #1582, o #1587, o #1589, o #1591, duas do #1586, o #1592, quatro do #1593, o #1596, o #1597, o #1599, o #1621, o #1710, o #1723, duas do #1736, o #1717, o #1716, o #1759, o #1712, o #1714, duas do #1730, o #1785 e o #1778, duas do #1772, o #1746, o #1770, o #1797, o #1806, o #1798, o #1805, o #1792, o #1765 e duas do #1796).</summary>
    public const int Current = 199;
}
