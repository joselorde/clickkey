# Pendentes — confirmar no PC do utilizador

Tudo o que o caderno de encargos marca como **[CONFIRMAR]**, mais o que só se verifica com o hardware e os jogos.

## 1. ✅ Nome do processo do MyWhoosh — CONFIRMADO (29/11/2026)
- No PC do MyWhoosh, com o jogo aberto, `Get-Process` devolveu um único processo: `MyWhoosh` (Id 8868), dono da janela «MyWhoosh», instalado pela Microsoft Store em `C:\Program Files\WindowsApps\MyWhooshTechnologyService.644173E064ED2_6.3.2.0_x64__…`.
- Coincide com o valor predefinido (`MyWhoosh`), usado no perfil MyWhoosh (destino) e na regra «MyWhoosh aberto → liga os Play». Nada a alterar.
- Ainda por ver em jogo: se o ClickKey reconhece a janela do MyWhoosh em primeiro plano (o perfil passa sozinho para «MyWhoosh» na página Andar).

## 2. [CONFIRMAR] Teclas do MyWhoosh (secção 6.4)
- Virar à esquerda `A` e à direita `D`, em «manter premido»: o avatar vira enquanto premido e para ao soltar?
- Mudança acima `K`, mudança abaixo `I`.
- Setas para navegar, `H` para esconder/mostrar a interface, `1`…`7` para os emotes.
- `R_A` = `Enter` e `R_B` = `Esc`.
- Nota: num ensaio anterior (ClickKey Play MyWhoosh v02, 12/11/2026) as mudanças funcionaram mas a direção pela rede não; esta versão usa só teclado e não foi possível testar A/D no jogo.

## 3. [CONFIRMAR] Patilhas dos Zwift Play
- Direção: no comando direito, valor < 0 = para dentro e > 0 = para fora; no esquerdo ao contrário. Não verificado em hardware no código de origem. Confirmar na página Andar (indicador da patilha e botão «‹ fora / dentro ›» que acende) e no Diagnóstico.
- Limiar no firmware 1.x: 60 por omissão (o BikeControl só aceita ±100). No 2.x: 25.

## 4. Hardware não disponível no desenvolvimento
- Nenhum comando foi ligado durante esta entrega: Bluetooth, Click V1 e Play estão testados só com mensagens sintéticas.
- Firmware dos Play do utilizador: 2.0.1 (diagnóstico do ensaio anterior). Confirmar se aparecem como **dois** dispositivos 0x0E (um por lado) ou como um só; a interface funciona nos dois casos.
- Play 1.x: campos protobuf desconhecidos são rejeitados (como pede a secção 8). Se um firmware 1.x enviar campos novos, as mensagens aparecem como «rejeitada» no Diagnóstico.
- Play 2.x: mensagens 0x23 sem `ButtonMap` são rejeitadas (em proto3 significariam «tudo premido»).
- Revisão de firmware (serviço Device Information) e bateria (0x19): mostrados se o comando os enviar.

## 5. Verificação final (secção 10)
Itens 1 a 7 da secção 10, a fazer pelo utilizador: instalar por cima da v02, Zwift com o Click V1 e os Play intocados, MyWhoosh com ligação automática dos Play, virar com ← / →, mudanças com patilhas e botões laterais, botões a acender na interface, editor com efeito imediato, libertação dos Play ao fechar o MyWhoosh.

## 6. Licença (decisão a confirmar)
- O caderno indicava o commit `577ed69` do BikeControl como GPL-3.0. Nesse commit o projeto está sob uma licença «Non-Commercial»; só a tag `gpl3` é GPL-3.0.
- Para manter a ClickKey GPL-3.0-only, `upstream-gpl` tem os ficheiros da tag `gpl3` (`zwift_play.dart`, `zwift_ride.dart`, `constants.dart`, `zwift_device.dart`, `my_whoosh.dart`, `base_device.dart`). `zwift_play_fw2.dart` e `prop_public/lib/protocol/zwift.pb.dart` (do commit 577ed69) **não** foram copiados; foram só consultados para confirmar factos. Ver `ATRIBUICOES.txt`.
