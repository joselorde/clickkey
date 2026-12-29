# Compilar o ClickKey 2.0

Requisitos: Windows 11 x64, Windows PowerShell 5.1 ou PowerShell 7, SDK .NET 10 e acesso a NuGet na primeira compilação (pacotes WPF-UI 4.3.0 e runtime). Para gerar o instalador, é necessário Inno Setup 7.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -DotNet 'C:\caminho\dotnet.exe' -InnoCompiler 'C:\caminho\ISCC.exe'
```

O script gera o ícone a partir da geometria vetorial em `Assets`, publica uma aplicação autónoma para `win-x64`, executa os testes internos (`validacao\testes.json`), cria o pacote de código, o pacote portátil e, se o Inno Setup for indicado, o instalador. No fim escreve `entrega\SHA256SUMS.txt`.

## Testes

- `ClickKey.exe --self-test --report testes.json`: os 41 testes da v02 sem alterações, mais os testes da 2.0 — protocolo dos Play 1.x (0x07) e 2.x (0x23), pacotes inválidos e aleatórios, motor de ações (toque, manter premido, contagem de referências, limite de 30 s, soltar tudo nos 5 eventos, duplo toque e pressão longa com relógio simulado), regras de ligação aos Play e migração das definições da v02.
- `ClickKey.exe --input-test --report teclado.json`: com a sessão do Windows desbloqueada. Abre uma janela temporária da própria aplicação, confirma o bloqueio fora do Zwift, escreve A e B, usa a seta esquerda, escreve C e depois testa «manter premido» (D em baixo durante 300 ms através do motor de ações, só para a própria janela) e «soltar tudo». Resultado esperado: `acbd`.
- `ClickKey.exe --render-preview <pasta> [--dark]`: gera imagens da interface (sem Bluetooth, com definições temporárias) a 1000×700 e 1220×840, e o editor a 200 %.
- `ClickKey.exe --data-dir <pasta> --minimized --smoke-exit 7`: arranque real com uma pasta de definições alternativa; sai sozinho pelo mesmo caminho do menu «Sair».

## Onde está cada parte

- `Protocol.cs`: Click V1 (inalterado desde a v02).
- `PlayProtocol.cs`: Zwift Play 1.x e 2.x, patilhas (limiar e histerese).
- `Bluetooth.cs`: pesquisa e ligação WinRT, generalizada para N dispositivos (serviço FC82 primeiro no firmware 2.x).
- `Keyboard.cs`: SendInput com scancodes (`MapVirtualKeyEx`, tecla estendida), toque e premir/soltar.
- `ActionEngine.cs`: motor de ações e segurança do teclado. `KeyboardSink.cs`: saída real.
- `ConnectionRules.cs`: regras de ligação aos Play (Zwift/MyWhoosh, a cada 2 s).
- `DeviceManager.cs`: ligações simultâneas e religação por dispositivo.
- `Profiles.cs`, `Settings.cs`: perfis, migração da v02 e diagnóstico.
- `AppController.cs`: liga tudo; `Ui\`: interface WPF + WPF-UI.

O programa não usa serviços na nuvem, contas, telemetria nem compras. Todo o código da aplicação é fornecido sob GPL-3.0-only. Os ficheiros GPL de referência encontram-se em `upstream-gpl`, com a licença original. Consultar `ATRIBUICOES.txt` e `licencas-terceiros`.
