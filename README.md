# Gamepad Doctor

Ferramenta open source para Windows que **mostra o controle ao vivo, diagnostica problemas de conexão e remapeia botões para teclado/mouse**. Funciona com qualquer controle XInput (Xbox 360, Xbox One/Series, GameSir, 8BitDo, clones) e reconhece receptores/dongles, inclusive os da GameSir.

É um executável único e leve, sem instalação e sem dependências externas: usa só o que já vem no Windows.

![Visualizar](docs/visualizar.png)

---

## Sumário

- [Funcionalidades](#funcionalidades)
- [Instalação e uso](#instalação-e-uso)
- [Como funciona (processos internos)](#como-funciona-processos-internos)
- [Guia de solução de problemas](#guia-de-solução-de-problemas)
- [Compilar a partir do código](#compilar-a-partir-do-código)
- [Estrutura do projeto](#estrutura-do-projeto)
- [Contribuindo](#contribuindo)
- [Licença](#licença)

---

## Funcionalidades

### Visualizar
- Controle desenhado ao vivo: botões, gatilhos (0–100%), direcional, Home/Guide e analógicos com a zona morta padrão marcada.
- Valores brutos dos eixos (LX, LY, RX, RY) e lista do que está pressionado.
- Slots **P1–P4** com indicação de quais estão conectados.
- Status do controle: tipo, bateria, suporte a vibração e quedas de conexão na sessão.
- **Teste de vibração** com os dois motores separados.
- **Teste de drift**: mede o quanto os analógicos se mexem parados.
- **Teste de botões**: marca cada botão já pressionado, para achar botão com defeito.

### Diagnóstico
![Diagnóstico](docs/diagnostico.png)

- Lista controles e receptores por USB e Bluetooth, com fabricante, VID:PID e status do driver.
- Identifica o **modo** do dispositivo: X-input, DirectInput/HID ou dongle sem controle.
- **Análise automática** com o passo a passo para resolver cada problema encontrado.
- **Histórico de conexões em tempo real**: mostra quando algo conecta, cai ou muda de modo.
- Atalhos para `joy.cpl` e para o Gerenciador de Dispositivos, e um botão para copiar o relatório completo.

### Remapear
![Remapear](docs/remapear.png)

- Cada botão, gatilho, direcional e direção do analógico esquerdo pode virar uma tecla ou um clique do mouse.
- Analógico direito como mouse, com sensibilidade ajustável.
- Perfil salvo em `perfil.txt`, ao lado do executável.

> O controle continua visível para os jogos. Em jogos com suporte nativo a controle, deixe o remapeamento desligado para não duplicar comandos.

---

## Instalação e uso

1. Baixe o repositório (**Code → Download ZIP**) ou clone:
   ```bash
   git clone https://github.com/silasdurans/gamepad-doctor.git
   ```
2. Abra o `GamepadDoctor.exe`.
3. Conecte o controle (cabo, dongle ou Bluetooth). A aba **Visualizar** mostra o controle ao vivo e a aba **Diagnóstico** explica o que o Windows está vendo.

Requisitos: Windows 10 ou 11 com .NET Framework 4.x (já vem instalado).

Opções de linha de comando:

| Opção | Efeito |
|---|---|
| `--tab N` | Abre direto numa aba (0 = Visualizar, 1 = Diagnóstico, 2 = Remapear) |
| `--demo` | Mostra o controle como conectado mesmo sem nenhum ligado (útil para capturas de tela e para desenvolver a interface) |

> O Windows SmartScreen pode avisar sobre o executável, porque ele não é assinado digitalmente. Se preferir, compile você mesmo a partir do código (veja abaixo). Leva poucos segundos.

---

## Como funciona (processos internos)

### 1. Leitura do controle (XInput)
- A cada ~10 ms o app lê o estado do slot selecionado com a `xinput1_4.dll`, a API oficial do Windows para controles no padrão Xbox.
- Usa a função não documentada `XInputGetStateEx` (ordinal `#100`), que também informa o botão **Home/Guide**. Se ela não existir, cai para a `XInputGetState` comum.
- Os outros slots são verificados só a cada 500 ms: consultar slots vazios no XInput é lento e travaria a interface.
- Quando um slot passa de conectado para desconectado, o evento entra no histórico e conta como **queda de conexão**.
- Tipo, vibração e bateria vêm de `XInputGetCapabilities` e `XInputGetBatteryInformation`, consultados uma vez por segundo.

### 2. Detecção de dispositivos (WMI + eventos do Windows)
- O app lista os dispositivos com WMI (`Win32_PnPEntity`) numa thread separada, para a interface não travar.
- Extrai o **VID:PID** do ID de cada dispositivo. Ele vale tanto no formato USB (`USB\VID_3537&PID_1040`) quanto no Bluetooth LE (`VID&02045E_PID&0B13`).
- Agrupa as entradas por VID:PID, porque um controle aparece no Windows como vários dispositivos (composto USB, interfaces HID, XInput).
- Classifica cada grupo:
  - **XInput**: tem classe `XnaComposite`, interface `&IG_` ou "XINPUT" no nome.
  - **Gamepad HID/DirectInput**: o nome contém "controlador de jogo", "game controller", "gamepad" etc., mas não é XInput.
  - **Erro de driver**: `ConfigManagerErrorCode` diferente de 0.
- Consulta uma tabela de fabricantes e produtos conhecidos (Microsoft, GameSir, Sony, Nintendo, 8BitDo, Logitech…) para explicar o que cada VID:PID significa.
- O app escuta a mensagem `WM_DEVICECHANGE`. Quando algo é conectado ou removido, ele espera ~0,9 s para os eventos se acumularem e refaz a varredura. Comparando com a lista anterior, registra o que **conectou** e o que foi **removido**.

### 3. Análise automática
Com os dispositivos e o estado do XInput, o app aplica estas regras:

| Regra | Condição detectada |
|---|---|
| Nenhum controle | Nenhum dispositivo de controle e nenhum slot XInput ativo |
| Erro de driver | `ConfigManagerErrorCode` ≠ 0 (ex.: 43 = falha de comunicação USB) |
| Dongle sem controle | Dongle GameSir em modo de espera (`3537:2106`) |
| Modo errado | Gamepad USB em modo DirectInput/HID (sem XInput) |
| XInput sem slot | Existe dispositivo XInput, mas nenhum slot ativo (controle desligado ou não pareado) |
| Nome na Steam | Controle XInput de outro fabricante, que a Steam mostra como "XInput Controller" |
| Quedas frequentes | 3 ou mais desconexões na sessão (interferência, bateria, cabo) |
| Drift | Teste de drift acima da zona morta padrão |

### 4. Teste de drift
- Durante 3 s, com os analógicos soltos, o app registra o maior deslocamento de cada analógico: `√(x² + y²)`, numa escala de 0 a 32767.
- Compara com as **zonas mortas padrão do XInput**: 7849 para o analógico esquerdo (~24%) e 8689 para o direito (~27%).
- Abaixo da zona morta está ok. Acima é drift, e o app sugere a zona morta mínima para configurar no jogo ou na Steam.

### 5. Remapeamento
- A cada leitura, compara o estado atual de cada entrada com o anterior e envia **pressionar** ou **soltar** só quando o estado muda.
- O envio usa `SendInput` com **scan codes** (`KEYEVENTF_SCANCODE`), não só teclas virtuais, para funcionar em jogos que leem o teclado em baixo nível (DirectInput/raw input). Setas, Insert, Delete etc. recebem a flag de tecla estendida.
- Os gatilhos contam como pressionados acima de 30/255. As direções do analógico esquerdo contam acima de ~50% de deflexão.
- No mouse pelo analógico direito, a velocidade cresce de forma quadrática depois da zona morta, para dar precisão em movimentos curtos. O movimento fracionário fica acumulado entre leituras.
- Ao desligar o remapeamento, trocar de slot, desconectar o controle ou fechar o app, todas as teclas pressionadas são soltas.

### 6. Interface
- WinForms com componentes desenhados à mão (GDI+), tema escuro neutro e suporte a DPI alto.
- O controle é um vetor: a silhueta é uma sequência de curvas Bézier desenhada na metade direita e espelhada para a esquerda, formando um contorno único. Botões, analógicos e direcional são formas vetoriais que acendem conforme o estado lido.
- A área do controle só é redesenhada quando o estado muda, para economizar CPU.

---

## Guia de solução de problemas

| Situação | O que fazer |
|---|---|
| "Nenhum controle detectado" | Teste outro cabo (muitos cabos só carregam, não passam dados), outra porta USB e confira se o controle está ligado. |
| Dongle GameSir aparece como `3537:2106` | O dongle está conectado, mas sem controle ligado a ele. Com o controle desligado, segure **Home + X** por ~3 s para ligar no modo PC. |
| Não pareia de jeito nenhum | Aperte o botão do dongle (se tiver) até piscar rápido e segure Home ou o botão de pareamento no controle até a luz ficar fixa. |
| Controle em modo DirectInput | Troque para o modo X-input (combinação de botões ou chave X/D, conforme o modelo). |
| Erro de driver (código 43, 10, 28…) | Troque de porta (direto no PC, sem hub), reconecte ou desinstale o dispositivo no Gerenciador e conecte de novo. |
| Steam mostra "XInput Controller" | Normal para controles que não são da Microsoft. Renomeie em Steam → Configurações → Controle → Preferências → Nome. |
| Conexão caindo | Use um extensor USB para deixar o dongle à vista do controle, afaste-o de portas USB 3.0 e confira a bateria. |
| Analógico andando sozinho | Rode o teste de drift e aumente a zona morta no jogo ou na Steam para o valor sugerido. |

As combinações de botões variam por modelo. Confira o manual do seu controle.

---

## Compilar a partir do código

Não precisa de Visual Studio nem de SDK: o compilador C# já vem no Windows.

```powershell
.\build.ps1
```

O script chama `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` e gera o `GamepadDoctor.exe` na raiz do projeto.

Ferramenta extra: `tools/xinput.ps1` é um leitor XInput em PowerShell, para testes rápidos no terminal:

```powershell
.\tools\xinput.ps1 -Seconds 15
```

---

## Estrutura do projeto

```
GamepadDoctor.cs    código-fonte (C# / WinForms, arquivo único)
build.ps1           script de compilação
GamepadDoctor.exe   executável pronto
docs/               capturas de tela
tools/xinput.ps1    leitor XInput de linha de comando
```

Organização do `GamepadDoctor.cs`:

| Bloco | Responsabilidade |
|---|---|
| `Native` | P/Invoke: XInput, `SendInput`, DWM (barra de título escura) e tema |
| `Pad` | Nomes das entradas, zonas mortas e o mapeamento botão → máscara de bits |
| `KnownDevices` | Tabelas de fabricantes, produtos e códigos de erro |
| `Theme` | Paleta, fontes e funções de desenho |
| Componentes | `Card`, `FlatButton`, `Toggle`, `Slider`, `DarkCombo`, `DeviceCard`, `TipList` etc. |
| `ControllerView` | Desenho do controle ao vivo |
| `MainForm` | Montagem das abas, loop de leitura, varredura de dispositivos, análise e remapeamento |

---

## Contribuindo

Contribuições são bem-vindas, especialmente:

- **Novos dispositivos conhecidos**: adicione o VID:PID e a descrição em `KnownDevices.Products`. Para descobrir o VID:PID do seu controle, use a aba Diagnóstico com "Mostrar todos os USB/HID" ligado.
- **Combinações de modo/pareamento** de outros modelos para o guia de solução de problemas.
- Correções e melhorias de interface.

Passo a passo:
1. Faça um fork e crie um branch: `git checkout -b minha-melhoria`
2. Compile com `.\build.ps1` e teste com um controle real.
3. Abra um Pull Request descrevendo o que mudou e com qual controle você testou.

---

## Licença

Distribuído sob a licença MIT. Veja [LICENSE](LICENSE).

Xbox é marca registrada da Microsoft e GameSir é marca registrada da Guangzhou Chicken Run Network Technology. Este projeto é independente e não é afiliado a nenhuma das duas.
