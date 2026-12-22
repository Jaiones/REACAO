# Avisos de componentes de terceiros

O Reação é distribuído sob AGPL-3.0-or-later (ver `LICENSE`). Os componentes abaixo são usados por outras licenças, que continuam valendo para eles.

## Servidor MCP (`Reacao.Mcp`, ADR 0090)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `ModelContextProtocol` | 2.4.0 | Apache-2.0 | SDK oficial do Model Context Protocol para C# (Microsoft e Anthropic) |
| `ModelContextProtocol.Core` | 2.4.0 | Apache-2.0 | Dependência do pacote acima |
| `Microsoft.Extensions.Hosting` | 10.0.14 | MIT | Hospedagem do processo do servidor |

## Máscara DWG (`Reacao.Editor`, ADR 0038)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `ACadSharp` | 3.8.67 | MIT | Leitura de DWG e DXF para a máscara de lançamento e DXF do modelo (6.2) (<https://github.com/DomCR/ACadSharp>) |
| `CSMath` | (com o ACadSharp) | MIT | Dependência do pacote acima |

Os textos completos das licenças estão nos pacotes publicados no NuGet (<https://www.nuget.org>). Ao redistribuir o servidor, mantenha este arquivo e as licenças junto do binário.

## Máscara em PDF vetorial (`Reacao.Editor`, ADR 0095)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `PdfPig` | 0.1.16 | Apache-2.0 | Leitura dos traços e das palavras de PDF vetorial como máscara |

## IFC (`Reacao.Interop`, ADR 0150)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `GeometryGymIFC_Core` | 26.11.30 | MIT | Leitura e escrita de IFC (modelo analítico) (<https://github.com/GeometryGym/GeometryGymIFC>) |

## Aplicativo e instaladores (`Reacao.App`, roteiro 10.4)

Os instaladores levam estes componentes. A pasta `licencas`, instalada com o programa, traz este arquivo, a `LICENSE` do Reação, os textos da Apache-2.0 e da OFL-1.1 e as licenças que acompanham os pacotes do .NET, SkiaSharp, HarfBuzzSharp, ANGLE e CommunityToolkit.

| Componente | Licença | Copyright |
| --- | --- | --- |
| Runtime do .NET 10 e `Microsoft.Extensions.*` | MIT | © Microsoft Corporation |
| Avalonia 12 (`Avalonia.*`) | MIT | 2013-2026 © The AvaloniaUI Project |
| ANGLE (`Avalonia.Angle.Windows.Natives`, só no Windows) | BSD-3-Clause | 2018 The ANGLE Project Authors |
| Fonte Inter (`Avalonia.Fonts.Inter`) | OFL-1.1 | The Inter Project Authors |
| `Dock.Avalonia` e `Dock.*` | MIT | © Wiesław Šoltés 2026 |
| `CommunityToolkit.Mvvm` | MIT | © .NET Foundation and Contributors |
| `SkiaSharp` e `HarfBuzzSharp` | MIT | © Microsoft Corporation |
| `MicroCom.Runtime` | MIT | 2021 © Nikita Tsukanov |
| `Tmds.DBus.Protocol` | MIT | Tom Deseyn |
| `ACadSharp` | MIT | © 2026 Albert Domenech |
| `GeometryGymIFC_Core` | MIT | © 2016 Geometry Gym Pty Ltd |

Texto da licença MIT, válido para os componentes MIT acima com o copyright de cada um:

> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Add-in do Revit (`Reacao.Revit`, ADR 0180)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `Nice3point.Revit.Api.RevitAPI` e `RevitAPIUI` | 2026.4.0 | MIT (o pacote) | Referências da API do Revit, só para compilar; não vão na distribuição. A API é da Autodesk e roda a do Revit instalado |
