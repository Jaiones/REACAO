# ADR 0095 — Entrada por croqui ou planta (PDF e DWG)

- **Situação:** proposta (aguarda aceite do João)
- **Data:** 08/12/2026
- **Frente:** IA (v0.3, mapa mental galho 14); completa o item 7 da ADR 0090. Pedido do consolidador.

## Contexto

O engenheiro quer lançar o modelo a partir do que já tem: a planta de arquitetura em DWG, uma prancha em PDF ou um croqui à mão. A Interface já fez a máscara DWG (formato 10, ADR 0038): o desenho fica de fundo, com escala, base e origem ajustadas pelo usuário, e o lançamento encaixa nas pontas das linhas. Falta o assistente ler essa planta e propor sobre ela, sem quebrar as regras da ADR 0090: a IA não produz número de engenharia e só propõe; o usuário aprova na tela.

## Decisão

### 1. Três tipos de entrada, três caminhos

| Entrada | Quem lê | Como vira modelo |
| --- | --- | --- |
| DWG ou DXF | o servidor, pela máscara do modelo (`reacao_ler_mascara`) | pontos em m do modelo → operações por coordenadas (ADR 0094) → proposta |
| PDF vetorial | o servidor, pela máscara (revisão de 08/12: item 4) | o usuário importa o PDF como máscara e calibra a escala; daí igual ao DWG |
| Croqui, foto ou PDF digitalizado | o cliente de IA, pela visão dele | só as cotas escritas, confirmadas pelo usuário → proposta |

### 2. DWG e DXF só pela máscara

- O servidor não abre DWG solto: lê **só as máscaras do modelo** (`ModelDocument.Underlays`), com o `DwgDrawing` e o `Underlay.World` que a Interface já usa. A escala, a base e a origem são as que o usuário conferiu na tela; a IA não calibra a planta.
- O desenho é procurado como no aplicativo: no caminho gravado e, se não existir, com o mesmo nome na pasta do `.reacao`.
- `reacao_ler_mascara`:
  - sem camadas, devolve só o resumo (máscaras, camadas, quantas linhas e textos, quais estão ocultas): plantas reais têm centenas de milhares de linhas;
  - com camadas (ou `*` para as visíveis) e, se quiser, uma região em m, devolve linhas e textos em m do modelo, arredondados a 0,1 mm (abaixo da tolerância de união de nós);
  - camada oculta só vem se pedida pelo nome; limite de 2000 linhas e 2000 textos por chamada, com aviso quando corta.
- O assistente usa os pontos como vieram em `acrescentar_barra`, `definir_apoio` e nas demais operações, e diz na justificativa de qual camada saíram. A proposta aparece na tela sobre a própria máscara, e o usuário aprova ou recusa.

### 3. Croqui e imagem: só cota escrita, sempre confirmada

As instruções do servidor (ADR 0093) ganham a regra: de croqui, foto ou PDF digitalizado, o cliente usa **só as cotas escritas**, nunca mede a imagem por proporção, lista todas as medidas e posições que entendeu e espera a confirmação antes de propor, como num pedido por voz. O servidor não processa imagem.

### 4. PDF vetorial como máscara (revisão de 08/12/2026)

Revisto a pedido do consolidador. O PDF vetorial entra **pela própria máscara**, sem conversão manual: `DwgDrawing.Read` aceita `.pdf` e devolve a mesma estrutura do DWG (`PdfDrawing`, biblioteca PdfPig 0.1.16, Apache-2.0). Assim a máscara, o encaixe e o `reacao_ler_mascara` valem para PDF sem mudança.
- Entram os **traços** (linhas, retângulos, curvas em pedaços) e as **palavras** como textos. Preenchimento puro fica de fora: é hachura ou texto convertido em curva, ruído no encaixe.
- **Camadas:** as camadas do CAD gravadas no PDF (conteúdo opcional, OCG) viram camadas da máscara com o mesmo nome; o que estiver fora delas fica na camada da página ("Página 1", "Página 2"...). Camada dentro de XObject (bloco reaproveitado) ainda não é separada pela PdfPig e cai na camada da página.
- A unidade é o ponto do papel (1/72 pol): a escala da planta vem da **calibração da máscara pelo usuário** (medir uma cota conhecida), como no DWG sem unidade. A IA não calibra.
- PDF digitalizado (imagem) não tem traço: a leitura recusa com o motivo, e ele segue o caminho do croqui.

O texto abaixo era a decisão original.

#### Decisão original: PDF vetorial fica para depois

Ler as linhas de um PDF vetorial no servidor (uma biblioteca como a PdfPig, Apache-2.0) daria a mesma saída da máscara, mas sem a calibração feita pelo usuário na tela. Fica para uma revisão desta ADR, se o uso pedir; até lá, a conversão para DWG mantém um caminho só.

### 5. Próximos passos (PR 2 em diante)

- **Contornos fechados com centro e medidas** (pilares e furos), **feito em 08/12/2026**, sem mexer no leitor da Interface: o servidor junta as linhas de cada camada pelas pontas coincidentes e devolve os laços fechados isolados (cada ponto ligado a duas linhas) como retângulo, círculo (vértices equidistantes do centro) ou polígono, com o centro pelo centroide de área e a largura e a altura em X e Y. Laço que encosta em outra linha da mesma camada fica de fora.
- Mostrar, na diferença da proposta, quando um ponto cai sobre uma linha da máscara (e de qual camada).

## Regras que não mudam

- A IA só propõe; nada entra sem aprovação na tela.
- Coordenada tirada da planta é dado de entrada, conferido pelo usuário. Esforço, deslocamento e verificação continuam só no solver.
- Nenhuma planta, PDF ou desenho de terceiros entra no repositório; os testes geram o DXF na hora.

## Consequências

- A primeira entrega usa só código que já existia (máscara, leitor ACadSharp, operações por coordenadas) e uma ferramenta de leitura.
- Plantas com camadas bem organizadas rendem mais; sem camadas, o filtro por região é o que resta.
