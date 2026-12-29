# ClickKey v03 — versão 2.0.0

## Base e regras
- Copiado da v02 (1.1.0) para `ClickKey_v03`: `src\ClickKey`, `build.ps1`, `installer`, `upstream-gpl`, `licencas-terceiros`, licenças, `BUILD.md`, `LEIA-ME.txt`, `NuGet.Config`. A pasta `ClickKey_v02` não foi alterada (verificado por SHA-256 de todos os ficheiros antes e depois).
- Mantidos o AppId do instalador, a pasta `%LOCALAPPDATA%\ClickKey` e o nome da instância única. Versão 2.0.0. Licença GPL-3.0-only.

## Modo Zwift (sem regressão)
- `Protocol.cs` inalterado. `Bluetooth.cs` e `Keyboard.cs` generalizados com alterações mínimas: tipo de dispositivo, serviço FC82, leitura opcional do firmware; mais teclas, modificadores e premir/soltar separados. O comportamento da v02 (toque de 65 ms, só com a janela do Zwift ativa, scancodes, bloqueio com tecla física premida, janela que muda) mantém-se.
- Perfil Zwift predefinido = v02: `C_Plus`/`C_Minus` com `PlusKey`/`MinusKey`, tipo Toque, destino `ZwiftApp`/`Zwift`; botões dos Play sem ação.
- Os 41 testes da v02 continuam a passar, sem alterações.

## Zwift Play
- Novo `PlayProtocol.cs`: firmware 1.x (0x07 PlayKeyPadStatus, campo omitido = premido, campos desconhecidos rejeitados) e 2.x (0x23 RideKeyPadStatus, máscara de bits, patilhas no campo 3 e, por robustez, no grupo do campo 2). Saudação RideOn ignorada, keep-alive 0x15 ignorado, bateria 0x19.
- Patilhas convertidas em `*_PaddleIn`/`*_PaddleOut` com limiar configurável (60 no 1.x, 25 no 2.x) e histerese; valores registados no diagnóstico e mostrados ao vivo.
- Mesmo modelo de botões para 1.x e 2.x (IDs da secção 4.2).
- Ligação simultânea de Click V1 + Play esquerdo + Play direito, cada um com a sua ligação e religação automática. Pesquisa única de 8 s para os três tipos.

## Regras de ligação e motor de ações
- Verificação dos processos a cada 2 s: Zwift aberto → os Play nunca são ligados (e são desligados se estiverem); MyWhoosh aberto e Zwift fechado → liga os Play (opção ativa por omissão); MyWhoosh fechado → solta teclas e desliga os Play. Botões «Ligar Play agora» / «Libertar Play».
- Motor de ações com Toque, Manter premido, Duplo toque (300 ms) e Pressão longa (550 ms), Ctrl/Shift/Alt, contagem de referências por tecla, limite de 30 s, e «soltar tudo» quando o dispositivo se desliga, o perfil muda, a janela deixa de ser o destino, o utilizador pausa ou a app fecha (incluindo exceção não tratada).
- Perfis Zwift e MyWhoosh, com destinos, escolha automática pela janela em primeiro plano ou manual, duplicar, renomear, repor, exportar/importar JSON.
- Migração automática das definições da v02, com cópia prévia para `settings.v1.json.bak`. `PlusKey`/`MinusKey` continuam a ser escritos para compatibilidade.

## Interface
- WPF + WPF-UI 4.3.0 (Fluent, Mica, tema claro/escuro/sistema, destaque laranja). Navegação lateral: Andar, Comandos, Perfis, Diagnóstico, Definições.
- Comandos desenhados com formas vetoriais próprias; botões clicáveis com distintivo da tecla; acendem ao premir; indicador da patilha com a direção detetada; bateria e sinal.
- Editor lateral: captura da próxima tecla (Esc cancela, Backspace limpa), Ações MyWhoosh, lista completa, tipo, duplo toque, pressão longa e teste numa caixa interna; guarda automaticamente.
- Ícone junto ao relógio (Abrir / Pausar / Libertar Play / Sair), instância única (um segundo arranque traz a janela para a frente), arranque com o Windows, minimizar para o relógio. Janela mínima 1000×700, verificada a 100 % e 200 %.

## Compilação e entrega
- `build.ps1` compatível com Windows PowerShell 5.1 e PowerShell 7; gera `SHA256SUMS.txt`.
- Instalador `ClickKey_Instalar_v03.exe` (mesmo AppId), `ClickKey_Portatil_v03.zip`, `ClickKey_Codigo_v03.zip`.
- `ATRIBUICOES.txt` e `upstream-gpl` atualizados com os ficheiros GPL da tag gpl3 do BikeControl. O commit 577ed69 indicado no caderno não é GPL (licença Non-Commercial) e não foi copiado: ver `ATRIBUICOES.txt` e `PENDENTES.md`.
