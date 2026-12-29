# Validação da ClickKey v03 (2.0.0)

Data: 29/11/2026. PC de desenvolvimento, Windows 11 Pro, SDK .NET 10.0.403, Inno Setup 7.1.1, WPF-UI 4.3.0.

## Compilação
- `build.ps1` (Windows PowerShell 5.1): publicação autónoma `win-x64` em Release, sem erros nem avisos. Registo em `compilacao-v03.log`.
- Instalador `ClickKey_Instalar_v03.exe` criado (mesmo AppId da v02, versão 2.0.0). Pacote portátil e pacote de código criados. Somas em `SHA256SUMS.txt`.

## Testes automáticos (`--self-test`, `testes.json`)
- **127 testes, 0 falhas.**
- 41 testes da v02, sem alterações: todos aprovados.
- Play 1.x (34): A no direito → `R_A`; ↑ no esquerdo → `L_Up`; campo omitido = premido; patilha ±100 em zigzag (`C8 01` / `C7 01`) nos dois lados com a direção da secção 4.2; limiar e histerese; pacotes truncados, varint inválido, enum inválido, tipo de fio errado e campos desconhecidos rejeitados sem exceção; 10 000 pacotes aleatórios sem exceção; saudação, keep-alive, bateria e tipos de anúncio.
- Play 2.x (18): `ButtonMap` todo a 1 = nada premido; bit 0x10 a 0 → `R_A`; `Location=1`, valor −30 → patilha direita (limiar 25); restantes bits; mensagens malformadas e aleatórias.
- Motor de ações (25): toque, manter premido, modificadores, contagem de referências, limite de 30 s, soltar tudo nos 5 eventos, duplo toque e pressão longa com relógio simulado, perfis predefinidos, novas teclas, exportar/importar.
- Regras de ligação (7): Zwift aberto → Play nunca ligam; MyWhoosh abre → liga; MyWhoosh fecha → solta teclas e desliga; opção automática; libertação manual; ligação manual.
- Migração (2): `settings.json` da v02 preservado (teclas, destino, último Click, religação) e copiado para `settings.v1.json.bak`.

## Teste real de teclado (`--input-test`, `teclado.json`)
- Aprovado: filtro de destino, A, B, seta esquerda (tecla estendida), C, **manter premido** (D em baixo 300 ms através do motor de ações) e **soltar tudo**. Texto obtido: `acbd`.

## Outras verificações
- Arranque real com definições da v02 numa pasta de teste (`--data-dir`, `--minimized`, `--smoke-exit`): migração com cópia `.bak`, arranque e saída pelo caminho do menu «Sair», código 0.
- Interface verificada por imagens geradas (`--render-preview`), temas claro e escuro, 1000×700 e 1220×840, e o editor a 200 %: sem cortes.
- `ClickKey_v02` intacta: 619 ficheiros com o mesmo SHA-256 antes e depois.
- Nome do processo do MyWhoosh confirmado pelo utilizador no PC do jogo (`Get-Process`, MyWhoosh aberto): `MyWhoosh`, dono da janela «MyWhoosh», versão Microsoft Store 6.3.2.0. Coincide com o predefinido.

## Não testado nesta entrega
- Bluetooth real (Click V1, Play 1.x/2.x), Zwift e MyWhoosh: ver `PENDENTES.md`.
- Instalação por cima da v02: o instalador não foi executado neste PC (a v02 não está instalada aqui).
