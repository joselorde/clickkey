// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;
using System.Text.Json;
using WinForms = System.Windows.Forms;

namespace ClickKey;

internal static class SelfTests
{
    public static int Run(string[] args)
    {
        AppLog.Persist = false; // os testes não escrevem no diagnóstico do utilizador
        var results = new List<object>();
        var failures = 0;
        var group = "v02";
        void Check(string name, Func<bool> run)
        {
            try { if (!run()) throw new Exception("Condição falsa"); results.Add(new { group, test = name, passed = true }); }
            catch (Exception ex) { failures++; results.Add(new { group, test = name, passed = false, error = ex.Message }); }
        }

        // ===================== Os 41 testes da v02 (sem alterações) =====================
        bool Parses(byte[] b, bool plus, bool minus) => ClickProtocol.TryParse(b, out var s) && s == new ButtonState(plus, minus);
        Check("plus down", () => Parses([0x37, 8, 0, 16, 1], true, false));
        Check("minus down", () => Parses([0x37, 8, 1, 16, 0], false, true));
        Check("both released", () => Parses([0x37, 8, 1, 16, 1], false, false));
        Check("both pressed", () => Parses([0x37, 8, 0, 16, 0], true, true));
        Check("protobuf omitted plus defaults to ON", () => Parses([0x37, 16, 1], true, false));
        Check("protobuf omitted minus defaults to ON", () => Parses([0x37, 8, 1], false, true));
        Check("protobuf empty message defaults", () => Parses([0x37], true, true));
        Check("field order independent", () => Parses([0x37, 16, 1, 8, 0], true, false));
        Check("duplicate enum follows last value", () => Parses([0x37, 8, 1, 8, 0, 16, 1], true, false));
        Check("unknown varint field skipped", () => Parses([0x37, 24, 0xac, 2, 8, 1, 16, 1], false, false));
        Check("unknown bytes field skipped", () => Parses([0x37, 26, 2, 99, 100, 8, 1, 16, 1], false, false));
        Check("unknown fixed32 skipped", () => Parses([0x37, 29, 1, 2, 3, 4, 8, 1, 16, 1], false, false));
        Check("unknown fixed64 skipped", () => Parses([0x37, 25, 1, 2, 3, 4, 5, 6, 7, 8, 8, 1, 16, 1], false, false));
        byte[][] invalid = [[], [0x19, 8, 0], [0x37, 8], [0x37, 0], [0x37, 8, 2], [0x37, 10, 0],
            [0x37, 24, 128], [0x37, 26, 10, 1], [0x37, 29, 1], [0x37, 25, 1], [0x37, 27],
            [0x37, 8, 128, 128, 128, 128, 128, 128, 128, 128, 128, 2]];
        for (var i = 0; i < invalid.Length; i++) { var n = i; Check("invalid packet " + i, () => !ClickProtocol.TryParse(invalid[n], out _)); }
        Check("parser handles random packets without exception", () =>
        {
            var random = new Random(971);
            for (var i = 0; i < 10000; i++) { var b = new byte[random.Next(0, 100)]; random.NextBytes(b); if (b.Length > 0) b[0] = 0x37; ClickProtocol.TryParse(b, out _); }
            return true;
        });
        Check("repeated Bluetooth notifications produce one press", () =>
        {
            var t = new PressTracker();
            return t.Update(new(true, false)) == new ButtonState(true, false) && t.Update(new(true, false)) == default && t.Update(new(true, false)) == default;
        });
        Check("release and repress produces new press", () =>
        {
            var t = new PressTracker(); t.Update(new(true, false)); t.Update(default);
            return t.Update(new(true, false)) == new ButtonState(true, false);
        });
        Check("independent simultaneous buttons", () =>
        {
            var t = new PressTracker(); t.Update(new(true, false));
            return t.Update(new(true, true)) == new ButtonState(false, true);
        });
        Check("reconnection resets button state", () =>
        {
            var t = new PressTracker(); t.Update(new(false, true)); t.Reset(); return t.Update(new(false, true)) == new ButtonState(false, true);
        });
        Check("rejects V2 manufacturer even if named Click", () => !ClickDiscovery.IsV1("Zwift Click", [0x0a]));
        Check("recognises V1 manufacturer without name", () => ClickDiscovery.IsV1("", [9]));
        Check("recognises BC1 name fallback", () => ClickDiscovery.IsV1("BC1 123", null));
        Check("rejects unrelated device", () => !ClickDiscovery.IsV1("Mouse", null));
        Check("foreground Zwift process recognised", () => Keyboard.IsZwift("ZwiftApp") && Keyboard.IsZwift("zwiftapp") && !Keyboard.IsZwift("ZwiftLauncher") && !Keyboard.IsZwift("notepad"));
        Check("Win32 INPUT size correct", () => Marshal.SizeOf<Keyboard.Input>() == (IntPtr.Size == 8 ? 40 : 28));
        Check("A is sent using physical scan code", () => { var input = Keyboard.MakeInput(0x41, false, IntPtr.Zero); return input.Type == 1 && input.Union.Keyboard.Scan != 0 && input.Union.Keyboard.Vk == 0 && input.Union.Keyboard.Flags == 8; });
        Check("key-up flag present", () => Keyboard.MakeInput(0x41, true, IntPtr.Zero).Union.Keyboard.Flags == 10);
        Check("arrow uses extended scan code", () => Keyboard.MakeInput(0x25, false, IntPtr.Zero).Union.Keyboard.Flags == 9);
        Check("key selections unique", () => KeyChoice.All.Select(k => k.VirtualKey).Distinct().Count() == KeyChoice.All.Length);
        Check("settings serialisation preserves selected keys", () =>
        {
            var s = new Settings { PlusKey = 0x43, MinusKey = 0x44, LastAddress = 0xabcdef123456, ZwiftOnly = false };
            var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
            return copy.PlusKey == 0x43 && copy.MinusKey == 0x44 && copy.LastAddress == 0xabcdef123456 && !copy.ZwiftOnly;
        });
        var v02Count = results.Count;

        // ===================== Play firmware 1.x (0x07) =====================
        group = "play-1.x";
        bool Play(byte[] b, ButtonSet expected) => PlayProtocol.TryParsePlay(b, out var r) && r.Digital == expected;
        ButtonSet Paddle(byte[] b, int threshold)
        {
            if (!PlayProtocol.TryParsePlay(b, out var r)) throw new Exception("rejeitado");
            return r.Digital.Union(new PaddleResolver().Resolve(r.Paddles, threshold));
        }
        // Campo 1 = RightPad (0 direito, 1 esquerdo); campos 2..7 = 1 (solto) salvo indicação.
        byte[] RightPad(byte f4 = 1, byte[]? extra = null) => [0x07, 0x08, 0x00, 0x10, 1, 0x18, 1, 0x20, f4, 0x28, 1, 0x30, 1, 0x38, 1, .. extra ?? []];
        byte[] LeftPad(byte f2 = 1, byte[]? extra = null) => [0x07, 0x08, 0x01, 0x10, f2, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 1, .. extra ?? []];
        Check("comando direito com A premido (campos 1=0, 4=0) → R_A", () => Play(RightPad(f4: 0), ButtonSet.Of(ButtonId.R_A)));
        Check("comando esquerdo (1=1) com ↑ (2=0) → L_Up", () => Play(LeftPad(f2: 0), ButtonSet.Of(ButtonId.L_Up)));
        Check("comando direito sem nada premido", () => Play(RightPad(), ButtonSet.Empty));
        Check("campo omitido = premido (campo 7 omitido → L_On)", () => Play([0x07, 0x08, 0x01, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 1], ButtonSet.Of(ButtonId.L_On)));
        Check("campo omitido = premido (campo 6 omitido → R_Side)", () => Play([0x07, 0x08, 0x00, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 1, 0x38, 1], ButtonSet.Of(ButtonId.R_Side)));
        Check("RightPad omitido vale ON = comando direito", () => PlayProtocol.TryParsePlay([0x07, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 1], out var r) && r.Digital.IsEmpty && r.Paddles.Single().Right);
        Check("mensagem vazia: todos os botões do direito premidos", () => Play([0x07], ButtonSet.Of(ButtonInfo.PlayRight[..6])));
        Check("mapa completo do esquerdo (←, →, ↓, SB)", () =>
            Play([0x07, 0x08, 1, 0x10, 1, 0x18, 0, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.L_Left)) &&
            Play([0x07, 0x08, 1, 0x10, 1, 0x18, 1, 0x20, 0, 0x28, 1, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.L_Right)) &&
            Play([0x07, 0x08, 1, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 0, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.L_Down)) &&
            Play([0x07, 0x08, 1, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 0, 0x38, 1], ButtonSet.Of(ButtonId.L_Side)));
        Check("mapa completo do direito (Y, Z, B, ligar)", () =>
            Play([0x07, 0x08, 0, 0x10, 0, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.R_Y)) &&
            Play([0x07, 0x08, 0, 0x10, 1, 0x18, 0, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.R_Z)) &&
            Play([0x07, 0x08, 0, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 0, 0x30, 1, 0x38, 1], ButtonSet.Of(ButtonId.R_B)) &&
            Play([0x07, 0x08, 0, 0x10, 1, 0x18, 1, 0x20, 1, 0x28, 1, 0x30, 1, 0x38, 0], ButtonSet.Of(ButtonId.R_On)));
        Check("zigzag: C8 01 = +100 e C7 01 = −100", () =>
            PlayProtocol.TryZigZag32(200, out var a) && a == 100 && PlayProtocol.TryZigZag32(199, out var b) && b == -100);
        Check("patilha direita +100 → para fora (R_PaddleOut)", () => Paddle(RightPad(extra: [0x40, 0xC8, 0x01]), 60) == ButtonSet.Of(ButtonId.R_PaddleOut));
        Check("patilha direita −100 → para dentro (R_PaddleIn)", () => Paddle(RightPad(extra: [0x40, 0xC7, 0x01]), 60) == ButtonSet.Of(ButtonId.R_PaddleIn));
        Check("patilha esquerda +100 → para dentro (L_PaddleIn)", () => Paddle(LeftPad(extra: [0x40, 0xC8, 0x01]), 60) == ButtonSet.Of(ButtonId.L_PaddleIn));
        Check("patilha esquerda −100 → para fora (L_PaddleOut)", () => Paddle(LeftPad(extra: [0x40, 0xC7, 0x01]), 60) == ButtonSet.Of(ButtonId.L_PaddleOut));
        Check("patilha abaixo do limiar (50 < 60) ignorada", () => Paddle(RightPad(extra: [0x40, 0x64]), 60).IsEmpty);
        Check("patilha com histerese: 100 → 50 mantém, 40 solta", () =>
        {
            var resolver = new PaddleResolver();
            var on = resolver.Resolve([new(true, 100)], 60);
            var hold = resolver.Resolve([new(true, 50)], 60);
            var off = resolver.Resolve([new(true, 40)], 60);
            return on == ButtonSet.Of(ButtonId.R_PaddleOut) && hold == on && off.IsEmpty;
        });
        Check("campo 9 (Analog_UD) é ignorado", () => Play(RightPad(extra: [0x48, 0xC8, 0x01]), ButtonSet.Empty));
        byte[][] badPlay =
        [
            [0x07, 0x08], [0x07, 0x40], [0x07, 0x40, 0xC8], [0x07, 0x10, 0x02], [0x07, 0x0A, 0x00], [0x07, 0x00],
            [0x07, 0x40, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02],
            [0x07, 0x50, 0x01], [0x07, 0x5A, 0x01, 0x00], [0x07, 0x08, 0x00, 0x7D, 1, 2, 3, 4],
            [0x37, 0x08, 0x00], [],
        ];
        var badNames = new[] { "truncado: tag sem valor", "truncado: patilha sem valor", "truncado: varint a meio", "enum inválido (2)",
            "tipo de fio errado", "tag zero", "varint inválido (11 bytes)", "campo desconhecido 10", "campo desconhecido com bytes",
            "campo desconhecido fixed32", "tipo de mensagem errado", "pacote vazio" };
        for (var i = 0; i < badPlay.Length; i++) { var n = i; Check("rejeitado sem exceção: " + badNames[n], () => !PlayProtocol.TryParsePlay(badPlay[n], out _)); }
        Check("pacotes aleatórios 0x07 sem exceção", () =>
        {
            var random = new Random(1207);
            for (var i = 0; i < 10000; i++) { var b = new byte[random.Next(0, 60)]; random.NextBytes(b); if (b.Length > 0) b[0] = 0x07; PlayProtocol.TryParsePlay(b, out _); }
            return true;
        });
        Check("resposta à saudação RideOn 01 04 não é evento de botões", () =>
            PlayProtocol.Classify([0x52, 0x69, 0x64, 0x65, 0x4F, 0x6E, 0x01, 0x04]) == ZwiftMessage.Handshake &&
            PlayProtocol.Classify([0x52, 0x69, 0x64, 0x65, 0x4F, 0x6E, 0x02, 0x03]) == ZwiftMessage.Handshake);
        Check("keep-alive 0x15 e bateria 0x19 (mensagem[1] = %)", () =>
            PlayProtocol.Classify([0x15]) == ZwiftMessage.KeepAlive &&
            PlayProtocol.TryParseBattery([0x19, 0x08, 0x55], out var pct) && pct == 85 && !PlayProtocol.TryParseBattery([0x19, 0x08], out _));
        Check("anúncio: 0x03 esquerdo, 0x02 direito, 0x0E firmware 2.x, Ride e Click V2 fora", () =>
            ClickDiscovery.Classify("", [0x03]) == DeviceKind.PlayLeft && ClickDiscovery.Classify("", [0x02]) == DeviceKind.PlayRight &&
            ClickDiscovery.Classify("", [0x0E]) == DeviceKind.PlayFw2 && ClickDiscovery.Classify("", [0x09]) == DeviceKind.ClickV1 &&
            ClickDiscovery.Classify("Zwift Ride", [0x07]) is null && ClickDiscovery.Classify("", [0x08]) is null &&
            ClickDiscovery.Classify("", [0x0A]) is null && ClickDiscovery.Classify("", [0x0B]) is null);
        Check("filtro de duplicados por transições (ButtonTracker)", () =>
        {
            var t = new ButtonTracker();
            var a = t.Update(ButtonSet.Of(ButtonId.R_A));
            var b = t.Update(ButtonSet.Of(ButtonId.R_A));
            var c = t.Update(ButtonSet.Empty);
            return a.Pressed == ButtonSet.Of(ButtonId.R_A) && b.Pressed.IsEmpty && b.Released.IsEmpty && c.Released == ButtonSet.Of(ButtonId.R_A);
        });

        // ===================== Play firmware 2.x (0x23) =====================
        group = "play-2.x";
        bool Ride(byte[] b, ButtonSet expected, int threshold = 25)
        {
            if (!PlayProtocol.TryParseRide(b, out var r)) return false;
            return r.Digital.Union(new PaddleResolver().Resolve(r.Paddles, threshold)) == expected;
        }
        byte[] AllReleased = [0x23, 0x08, 0xFF, 0xFF, 0x03];
        Check("ButtonMap com todos os bits a 1 = nada premido", () => Ride(AllReleased, ButtonSet.Empty));
        Check("bit 0x10 a 0 → R_A", () => Ride([0x23, 0x08, 0xEF, 0xFF, 0x03], ButtonSet.Of(ButtonId.R_A)));
        Check("patilha Location=1, valor −30 → patilha direita (limiar 25)", () => Ride([.. AllReleased, 0x1A, 0x04, 0x08, 0x01, 0x10, 0x3B], ButtonSet.Of(ButtonId.R_PaddleIn)));
        Check("patilha Location=1, valor −20 abaixo do limiar", () => Ride([.. AllReleased, 0x1A, 0x04, 0x08, 0x01, 0x10, 0x27], ButtonSet.Empty));
        Check("patilha Location=0, valor +30 → patilha esquerda para dentro", () => Ride([.. AllReleased, 0x1A, 0x04, 0x08, 0x00, 0x10, 0x3C], ButtonSet.Of(ButtonId.L_PaddleIn)));
        Check("patilha esquerda com Location omitido (proto3) e valor −30 → para fora", () => Ride([.. AllReleased, 0x1A, 0x02, 0x10, 0x3B], ButtonSet.Of(ButtonId.L_PaddleOut)));
        Check("botão lateral = shift up L/R", () =>
            Ride([0x23, 0x08, 0xFF, 0xFD, 0x03], ButtonSet.Of(ButtonId.L_Side)) && Ride([0x23, 0x08, 0xFF, 0xDF, 0x03], ButtonSet.Of(ButtonId.R_Side)));
        Check("setas, Y/Z/B e ligar L/R", () =>
            Ride([0x23, 0x08, 0xFE, 0xFF, 0x03], ButtonSet.Of(ButtonId.L_Left)) && Ride([0x23, 0x08, 0xFD, 0xFF, 0x03], ButtonSet.Of(ButtonId.L_Up)) &&
            Ride([0x23, 0x08, 0xFB, 0xFF, 0x03], ButtonSet.Of(ButtonId.L_Right)) && Ride([0x23, 0x08, 0xF7, 0xFF, 0x03], ButtonSet.Of(ButtonId.L_Down)) &&
            Ride([0x23, 0x08, 0xDF, 0xFF, 0x03], ButtonSet.Of(ButtonId.R_B)) && Ride([0x23, 0x08, 0xBF, 0xFF, 0x03], ButtonSet.Of(ButtonId.R_Y)) &&
            Ride([0x23, 0x08, 0xFF, 0xFE, 0x03], ButtonSet.Of(ButtonId.R_Z)) && Ride([0x23, 0x08, 0xFF, 0xEF, 0x03], ButtonSet.Of(ButtonId.L_On)) &&
            Ride([0x23, 0x08, 0xFF, 0xFF, 0x01], ButtonSet.Of(ButtonId.R_On)));
        // 0x99FF: bits 0x200, 0x400, 0x2000 e 0x4000 a 0.
        Check("bits só do Ride (shift down, power-up) são ignorados", () => Ride([0x23, 0x08, 0xFF, 0xB3, 0x02], ButtonSet.Empty));
        Check("grupo analógico do campo 2 também é aceite", () => Ride([.. AllReleased, 0x12, 0x06, 0x0A, 0x04, 0x08, 0x01, 0x10, 0x3B], ButtonSet.Of(ButtonId.R_PaddleIn)));
        Check("sem ButtonMap a mensagem é rejeitada (seria «tudo premido»)", () => !PlayProtocol.TryParseRide([0x23, 0x1A, 0x04, 0x08, 0x01, 0x10, 0x3B], out _));
        byte[][] badRide = [[0x23], [0x23, 0x08], [0x23, 0x08, 0xFF], [0x23, 0x1A, 0x09, 0x08], [0x23, 0x0A, 0x00], [0x23, 0x08, 0xFF, 0xFF, 0x03, 0x1A, 0x02, 0x08, 0x05]];
        for (var i = 0; i < badRide.Length; i++) { var n = i; Check("2.x malformado rejeitado sem exceção #" + i, () => !PlayProtocol.TryParseRide(badRide[n], out _)); }
        Check("pacotes aleatórios 0x23 sem exceção", () =>
        {
            var random = new Random(2323);
            for (var i = 0; i < 10000; i++) { var b = new byte[random.Next(0, 60)]; random.NextBytes(b); if (b.Length > 0) b[0] = 0x23; PlayProtocol.TryParseRide(b, out _); }
            return true;
        });

        // ===================== Motor de ações =====================
        group = "motor";
        (ActionEngine Engine, FakeSink Sink, ManualClock Clock, Profile Profile) NewEngine(Action<Profile>? setup = null)
        {
            var sink = new FakeSink();
            var clock = new ManualClock();
            var engine = new ActionEngine(sink, clock);
            var profile = new Profile { Id = "teste", Name = "Teste", Targets = ["notepad"] };
            setup?.Invoke(profile);
            engine.SetProfile(profile);
            return (engine, sink, clock, profile);
        }
        Check("toque: tecla em baixo, 65 ms, em cima (um impulso por pressão)", () =>
        {
            var (e, s, _, _) = NewEngine(p => p.Set(ButtonId.C_Plus, ButtonMapping.Tap(0x41)));
            e.ButtonDown("click", ButtonId.C_Plus); e.ButtonDown("click", ButtonId.C_Plus); e.ButtonUp("click", ButtonId.C_Plus);
            return s.Is("tap:41") && ActionEngine.TapMs == 65;
        });
        Check("manter premido: em baixo ao premir, em cima ao soltar", () =>
        {
            var (e, s, _, _) = NewEngine(p => p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)));
            e.ButtonDown("play", ButtonId.L_Left);
            var down = s.Is("down:41");
            e.ButtonUp("play", ButtonId.L_Left);
            return down && s.Is("down:41", "up:41") && e.HeldKeys.Count == 0;
        });
        Check("manter premido com Ctrl: modificador primeiro, solta pela ordem inversa", () =>
        {
            var (e, s, _, _) = NewEngine(p => p.Set(ButtonId.L_Left, new ButtonMapping { Type = ActionType.Hold, Key = new(0x41, Ctrl: true) }));
            e.ButtonDown("play", ButtonId.L_Left); e.ButtonUp("play", ButtonId.L_Left);
            return s.Is("down:11", "down:41", "up:41", "up:11");
        });
        Check("contagem de referências: dois botões na mesma tecla, sobe só quando ambos soltam", () =>
        {
            var (e, s, _, _) = NewEngine(p => { p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)); p.Set(ButtonId.R_Z, ButtonMapping.Hold(0x41)); });
            e.ButtonDown("l", ButtonId.L_Left); e.ButtonDown("r", ButtonId.R_Z);
            var count = e.HeldCount(0x41);
            e.ButtonUp("l", ButtonId.L_Left);
            var stillDown = s.Is("down:41");
            e.ButtonUp("r", ButtonId.R_Z);
            return count == 2 && stillDown && s.Is("down:41", "up:41");
        });
        Check("limite de segurança de 30 s solta e regista", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)));
            var logged = false; e.Log += m => logged |= m.Contains("30 s");
            e.ButtonDown("play", ButtonId.L_Left);
            c.Advance(29_999);
            var before = s.Is("down:41");
            c.Advance(1);
            e.ButtonUp("play", ButtonId.L_Left);
            return before && s.Is("down:41", "up:41") && logged;
        });
        Check("destino recusado: tecla não fica contada nem é solta depois", () =>
        {
            var (e, s, _, _) = NewEngine(p => p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)));
            s.Block = true;
            e.ButtonDown("play", ButtonId.L_Left); e.ButtonUp("play", ButtonId.L_Left);
            return s.Events.Count == 0 && e.HeldKeys.Count == 0;
        });
        Check("toque ignorado se a mesma tecla estiver mantida por outro botão", () =>
        {
            var (e, s, _, _) = NewEngine(p => { p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)); p.Set(ButtonId.C_Plus, ButtonMapping.Tap(0x41)); });
            e.ButtonDown("play", ButtonId.L_Left); e.ButtonDown("click", ButtonId.C_Plus);
            return s.Is("down:41");
        });
        void ReleaseCase(string name, Action<ActionEngine, Profile> trigger)
        {
            Check("soltar tudo quando " + name, () =>
            {
                var (e, s, c, p) = NewEngine(p => { p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)); p.Set(ButtonId.R_A, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43) }); });
                e.ButtonDown("play", ButtonId.L_Left);
                e.ButtonDown("play", ButtonId.R_A); e.ButtonUp("play", ButtonId.R_A); // toque simples pendente
                trigger(e, p);
                c.Advance(1000);
                e.ButtonUp("play", ButtonId.L_Left);
                return s.Is("down:41", "up:41") && e.HeldKeys.Count == 0;
            });
        }
        ReleaseCase("o dispositivo se desliga", (e, _) => e.DeviceDisconnected("play"));
        ReleaseCase("o perfil muda", (e, _) => e.SetProfile(new Profile { Id = "outro" }));
        ReleaseCase("a janela ativa deixa de ser o destino", (e, _) => e.ForegroundChanged(false));
        ReleaseCase("o utilizador pausa", (e, _) => e.SetPaused(true));
        ReleaseCase("a app fecha", (e, _) => e.Shutdown());
        Check("depois de pausar e retomar, só uma nova pressão envia", () =>
        {
            var (e, s, _, _) = NewEngine(p => p.Set(ButtonId.L_Left, ButtonMapping.Hold(0x41)));
            e.ButtonDown("play", ButtonId.L_Left); e.SetPaused(true); e.SetPaused(false); e.ButtonUp("play", ButtonId.L_Left);
            e.ButtonDown("play", ButtonId.L_Left);
            return s.Is("down:41", "up:41", "down:41");
        });
        Check("duplo toque: 2 pressões em menos de 300 ms → ação dupla", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_A, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43) }));
            e.ButtonDown("r", ButtonId.R_A); c.Advance(80); e.ButtonUp("r", ButtonId.R_A); c.Advance(120);
            e.ButtonDown("r", ButtonId.R_A); c.Advance(80); e.ButtonUp("r", ButtonId.R_A); c.Advance(1000);
            return s.Is("tap:43");
        });
        Check("duplo toque configurado: toque simples só depois de 300 ms", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_A, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43) }));
            e.ButtonDown("r", ButtonId.R_A); c.Advance(80); e.ButtonUp("r", ButtonId.R_A);
            c.Advance(219); var early = s.Events.Count == 0;
            c.Advance(1);
            return early && s.Is("tap:42");
        });
        Check("duplo toque: pressões separadas por mais de 300 ms são dois toques", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_A, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43) }));
            e.ButtonDown("r", ButtonId.R_A); e.ButtonUp("r", ButtonId.R_A); c.Advance(350);
            e.ButtonDown("r", ButtonId.R_A); e.ButtonUp("r", ButtonId.R_A); c.Advance(350);
            return s.Is("tap:42", "tap:42");
        });
        Check("duplo toque só atrasa o botão configurado", () =>
        {
            var (e, s, c, _) = NewEngine(p => { p.Set(ButtonId.R_A, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43) }); p.Set(ButtonId.R_B, ButtonMapping.Tap(0x44)); });
            e.ButtonDown("r", ButtonId.R_A); e.ButtonDown("r", ButtonId.R_B);
            var immediate = s.Is("tap:44");
            c.Advance(300);
            return immediate && s.Is("tap:44", "tap:42");
        });
        Check("pressão longa: mais de 550 ms → ação longa, sem toque ao soltar", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_Y, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), LongPress = new(0x45) }));
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(549); var none = s.Events.Count == 0;
            c.Advance(1); e.ButtonUp("r", ButtonId.R_Y); c.Advance(1000);
            return none && s.Is("tap:45");
        });
        Check("pressão longa configurada: soltar antes de 550 ms → toque normal", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_Y, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), LongPress = new(0x45) }));
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(200); e.ButtonUp("r", ButtonId.R_Y); c.Advance(1000);
            return s.Is("tap:42");
        });
        Check("pressão longa + duplo toque no mesmo botão", () =>
        {
            var (e, s, c, _) = NewEngine(p => p.Set(ButtonId.R_Y, new ButtonMapping { Type = ActionType.Tap, Key = new(0x42), DoubleTap = new(0x43), LongPress = new(0x45) }));
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(100); e.ButtonUp("r", ButtonId.R_Y); c.Advance(100);
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(100); e.ButtonUp("r", ButtonId.R_Y); c.Advance(1000);
            var dbl = s.Is("tap:43");
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(600); e.ButtonUp("r", ButtonId.R_Y); c.Advance(1000);
            var lng = s.Is("tap:43", "tap:45");
            e.ButtonDown("r", ButtonId.R_Y); c.Advance(100); e.ButtonUp("r", ButtonId.R_Y); c.Advance(1000);
            return dbl && lng && s.Is("tap:43", "tap:45", "tap:42");
        });
        Check("alteração no editor aplica-se de imediato à pressão seguinte", () =>
        {
            var (e, s, _, p) = NewEngine(p => p.Set(ButtonId.C_Plus, ButtonMapping.Tap(0x41)));
            e.ButtonDown("c", ButtonId.C_Plus); e.ButtonUp("c", ButtonId.C_Plus);
            p.Set(ButtonId.C_Plus, ButtonMapping.Tap(0x5a));
            e.ButtonDown("c", ButtonId.C_Plus); e.ButtonUp("c", ButtonId.C_Plus);
            return s.Is("tap:41", "tap:5A");
        });
        Check("perfil Zwift predefinido = v02 (Toque, PlusKey/MinusKey, destino ZwiftApp/Zwift, Play sem ação)", () =>
        {
            var z = ProfileDefaults.Zwift(0x43, 0x44);
            return z.Get(ButtonId.C_Plus) is { Type: ActionType.Tap, Key.Vk: 0x43 } && z.Get(ButtonId.C_Minus) is { Type: ActionType.Tap, Key.Vk: 0x44 } &&
                z.IsTarget("ZwiftApp") && z.IsTarget("zwift") && !z.IsTarget("ZwiftLauncher") &&
                ButtonInfo.PlayLeft.Concat(ButtonInfo.PlayRight).All(b => !z.Get(b).IsActive);
        });
        Check("perfil MyWhoosh predefinido (secção 6.4)", () =>
        {
            var m = ProfileDefaults.MyWhoosh();
            return m.Get(ButtonId.L_Left) is { Type: ActionType.Hold, Key.Vk: 0x41 } && m.Get(ButtonId.L_Right) is { Type: ActionType.Hold, Key.Vk: 0x44 } &&
                m.Get(ButtonId.L_Side).Key!.Vk == 0x49 && m.Get(ButtonId.R_Side).Key!.Vk == 0x4b &&
                m.Get(ButtonId.L_PaddleIn).Key!.Vk == 0x49 && m.Get(ButtonId.L_PaddleOut).Key!.Vk == 0x49 &&
                m.Get(ButtonId.R_PaddleIn).Key!.Vk == 0x4b && m.Get(ButtonId.R_PaddleOut).Key!.Vk == 0x4b &&
                m.Get(ButtonId.L_Up).Key!.Vk == 0x26 && m.Get(ButtonId.L_Down).Key!.Vk == 0x28 && m.Get(ButtonId.R_Y).Key!.Vk == 0x26 &&
                m.Get(ButtonId.R_A).Key!.Vk == 0x0d && m.Get(ButtonId.R_B).Key!.Vk == 0x1b && m.Get(ButtonId.R_Z).Key!.Vk == 0x31 &&
                m.Get(ButtonId.L_On).Key!.Vk == 0x48 && m.Get(ButtonId.R_On).Key!.Vk == 0x48 && !m.Get(ButtonId.C_Plus).IsActive;
        });
        Check("teclas novas: Page Up/Down, Home/End, numérico, - + , .", () =>
            new ushort[] { 0x21, 0x22, 0x24, 0x23, 0x60, 0x69, 0x6b, 0x6d, 0xbd, 0xbb, 0xbc, 0xbe }.All(KeyChoice.IsKnown) &&
            Keyboard.MakeInput(0x21, false, IntPtr.Zero).Union.Keyboard.Flags == 9 && Keyboard.MakeInput(0x60, false, IntPtr.Zero).Union.Keyboard.Flags == 8);
        Check("exportar e importar perfil em JSON", () =>
        {
            var json = ProfileDefaults.Export(ProfileDefaults.MyWhoosh());
            var p = ProfileDefaults.Import(json);
            return p.Id != ProfileDefaults.MyWhooshId && p.Get(ButtonId.L_Left) is { Type: ActionType.Hold, Key.Vk: 0x41 } && json.Contains("\"Hold\"");
        });

        // ===================== Regras de ligação (secção 5) =====================
        group = "ligacao";
        (GameSupervisor Sup, List<string> Calls, Func<bool> Active, Action<GameSnapshot> Set) NewSupervisor()
        {
            var calls = new List<string>();
            var snapshot = new GameSnapshot(false, false);
            var active = false;
            var sup = new GameSupervisor(new PlayConnectionPolicy(), () => snapshot, () => active,
                _ => { calls.Add("ligar"); active = true; }, _ => { calls.Add("desligar"); active = false; }, _ => calls.Add("soltar"));
            return (sup, calls, () => active, s => snapshot = s);
        }
        Check("Zwift aberto → os Play nunca são ligados (mesmo com MyWhoosh aberto)", () =>
        {
            var (sup, calls, _, set) = NewSupervisor();
            set(new(true, false)); sup.Tick();
            set(new(true, true)); sup.Tick(); sup.Tick();
            return calls.Count == 0 && !sup.Policy.RequestConnect(new(true, true)) && sup.Tick().Action == PlayAction.None;
        });
        Check("Zwift abre com os Play ligados → solta teclas e desliga primeiro", () =>
        {
            var (sup, calls, active, set) = NewSupervisor();
            set(new(false, true)); sup.Tick();
            set(new(true, true)); sup.Tick();
            return calls.SequenceEqual(["ligar", "soltar", "desligar"]) && !active();
        });
        Check("MyWhoosh abre (Zwift fechado) → liga os Play", () =>
        {
            var (sup, calls, active, set) = NewSupervisor();
            sup.Tick(); set(new(false, true)); sup.Tick(); sup.Tick();
            return calls.SequenceEqual(["ligar"]) && active();
        });
        Check("MyWhoosh fecha → solta teclas e desliga os Play", () =>
        {
            var (sup, calls, active, set) = NewSupervisor();
            set(new(false, true)); sup.Tick();
            set(new(false, false)); sup.Tick(); sup.Tick();
            return calls.SequenceEqual(["ligar", "soltar", "desligar"]) && !active();
        });
        Check("opção «Ligar os Play quando o MyWhoosh abrir» desativada → não liga", () =>
        {
            var (sup, calls, _, set) = NewSupervisor();
            sup.Policy.AutoConnect = false;
            set(new(false, true)); sup.Tick();
            return calls.Count == 0;
        });
        Check("«Libertar Play» mantém-nos livres até o MyWhoosh voltar a abrir", () =>
        {
            var (sup, calls, active, set) = NewSupervisor();
            set(new(false, true)); sup.Tick();
            sup.Policy.RequestRelease(); sup.Tick(); sup.Tick();
            var released = !active();
            set(new(false, false)); sup.Tick();
            set(new(false, true)); sup.Tick();
            return released && active() && calls.SequenceEqual(["ligar", "soltar", "desligar", "soltar", "ligar"]);
        });
        Check("«Ligar Play agora» funciona com o Zwift fechado e o MyWhoosh fechado", () =>
        {
            var (sup, calls, active, _) = NewSupervisor();
            var ok = sup.Policy.RequestConnect(new(false, false));
            sup.Tick();
            return ok && active() && calls.SequenceEqual(["ligar"]);
        });

        // ===================== Migração das definições da v02 =====================
        group = "migracao";
        Check("migração de settings.json da v02 preserva tudo e faz cópia .bak", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ClickKey-teste-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var v1 = """
                {
                  "PlusKey": 67,
                  "MinusKey": 39,
                  "ZwiftOnly": false,
                  "LastAddress": 123456789012345,
                  "LastName": "O meu Click",
                  "AutoReconnect": false
                }
                """;
                File.WriteAllText(Path.Combine(dir, "settings.json"), v1);
                var s = Settings.Load(dir);
                var backup = Path.Combine(dir, "settings.v1.json.bak");
                var saved = File.ReadAllText(Path.Combine(dir, "settings.json"));
                var again = Settings.Load(dir);
                return s.PlusKey == 67 && s.MinusKey == 39 && !s.ZwiftOnly && s.LastAddress == 123456789012345 && s.LastName == "O meu Click" && !s.AutoReconnect &&
                    File.Exists(backup) && File.ReadAllText(backup) == v1 && saved.Contains("\"SchemaVersion\": 2") &&
                    s.ZwiftProfile.Get(ButtonId.C_Plus) is { Type: ActionType.Tap, Key.Vk: 67 } && s.ZwiftProfile.Get(ButtonId.C_Minus) is { Type: ActionType.Tap, Key.Vk: 39 } &&
                    s.Devices.Single() is { Address: 123456789012345, Kind: DeviceKind.ClickV1, Name: "O meu Click" } &&
                    again.PlusKey == 67 && again.MinusKey == 39 && !again.ZwiftOnly && again.Profiles.Count == 2 && File.ReadAllText(backup) == v1;
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
        Check("PlusKey/MinusKey continuam a acompanhar o perfil Zwift (compatível com a v02)", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ClickKey-teste-" + Guid.NewGuid().ToString("N"));
            try
            {
                var s = Settings.Load(dir);
                s.ZwiftProfile.Set(ButtonId.C_Plus, ButtonMapping.Tap(0x4b));
                s.Save();
                var v02View = JsonSerializer.Deserialize<V02Settings>(File.ReadAllText(Path.Combine(dir, "settings.json")))!;
                return v02View.PlusKey == 0x4b && v02View.MinusKey == 0x42 && v02View.ZwiftOnly;
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        WriteReport(args, new { suite = "ClickKey 2.0 automated checks", tests = results.Count, failures, v02Tests = v02Count, results,
            hardwareTested = false, zwiftTested = false, myWhooshTested = false });
        return failures == 0 ? 0 : 1;
    }

    /// <summary>As propriedades que a v02 lê do ficheiro.</summary>
    private sealed class V02Settings
    {
        public ushort PlusKey { get; set; }
        public ushort MinusKey { get; set; }
        public bool ZwiftOnly { get; set; }
    }

    private sealed class FakeSink : IKeySink
    {
        public readonly List<string> Events = [];
        public bool Block;
        public string? Down(ushort vk, Profile profile) { if (Block) return "bloqueado"; Events.Add($"down:{vk:X2}"); return null; }
        public void Up(ushort vk) => Events.Add($"up:{vk:X2}");
        public void Tap(KeyStroke stroke, Profile profile, string label) => Events.Add($"tap:{stroke.Vk:X2}");
        public bool Is(params string[] expected) => Events.SequenceEqual(expected);
    }

    public static int InputTest(string[] args)
    {
        var failures = 0;
        WinForms.Application.EnableVisualStyles();
        using var form = new WinForms.Form { Text = "ClickKey · teste automático de teclado", ClientSize = new System.Drawing.Size(520, 160), StartPosition = WinForms.FormStartPosition.CenterScreen, TopMost = true };
        var box = new WinForms.TextBox { Dock = WinForms.DockStyle.Fill, Multiline = true, Font = new System.Drawing.Font("Segoe UI", 16) };
        form.Controls.Add(box);
        form.Shown += async (_, _) =>
        {
            try
            {
                form.Activate(); box.Focus();
                var deadline = DateTime.UtcNow.AddSeconds(45);
                while (!form.ContainsFocus || !box.Focused || !Keyboard.IsForegroundWindow(form.Handle))
                {
                    if (DateTime.UtcNow >= deadline) throw new Exception("A janela de teste não recebeu foco; nenhuma tecla foi enviada.");
                    await Task.Delay(100);
                }
                var blocked = await Keyboard.TapAsync(0x41, true, form.Handle);
                if (box.Text.Length != 0 || !blocked.Contains("primeiro plano")) throw new Exception("Filtro de destino falhou");
                foreach (ushort key in new ushort[] { 0x41, 0x42, 0x25, 0x43 })
                {
                    var sent = await Keyboard.TapAsync(key, false, form.Handle);
                    if (!sent.StartsWith("Tecla enviada")) throw new Exception(sent);
                    await Task.Delay(100);
                }
                if (!box.Text.Equals("acb", StringComparison.OrdinalIgnoreCase)) throw new Exception("Esperado acb; recebido " + box.Text);

                // 2.0: «manter premido» através do motor de ações e da saída real.
                // Destino = o próprio processo de teste: nenhuma tecla pode ir parar a outra janela.
                var sink = new KeyboardSink(() => true);
                var engine = new ActionEngine(sink, new ManualClock());
                var profile = new Profile { Id = "teste", Targets = [System.Diagnostics.Process.GetCurrentProcess().ProcessName] };
                profile.Set(ButtonId.L_Left, ButtonMapping.Hold(0x44));
                engine.SetProfile(profile);
                box.SelectionStart = box.Text.Length;
                engine.ButtonDown("teste", ButtonId.L_Left);
                await Task.Delay(300);
                var heldWhilePressed = Keyboard.IsKeyDown(0x44) && engine.HeldCount(0x44) == 1;
                engine.ButtonUp("teste", ButtonId.L_Left);
                await Task.Delay(150);
                var releasedAfter = !Keyboard.IsKeyDown(0x44) && engine.HeldKeys.Count == 0;
                if (!heldWhilePressed) throw new Exception("Manter premido: a tecla D não ficou em baixo.");
                if (!releasedAfter) throw new Exception("Manter premido: a tecla D não foi solta.");
                if (!box.Text.Equals("acbd", StringComparison.OrdinalIgnoreCase)) throw new Exception("Esperado acbd; recebido " + box.Text);
                var typed = box.Text;
                // Segurança: «soltar tudo» com uma tecla em baixo.
                engine.ButtonDown("teste", ButtonId.L_Left);
                await Task.Delay(100);
                engine.ForegroundChanged(false);
                await Task.Delay(100);
                if (Keyboard.IsKeyDown(0x44)) throw new Exception("Soltar tudo: a tecla D ficou em baixo.");
                engine.ButtonUp("teste", ButtonId.L_Left);
                WriteReport(args, new { suite = "Win32 real input", passed = true, typed, extendedArrow = true, zwiftFilter = true,
                    holdKey = true, releaseAll = true, hardwareTested = false, zwiftTested = false });
            }
            catch (Exception ex) { failures++; WriteReport(args, new { suite = "Win32 real input", passed = false, error = ex.Message }); }
            finally { form.Close(); }
        };
        WinForms.Application.Run(form);
        return failures == 0 ? 0 : 1;
    }

    private static void WriteReport(string[] args, object data)
    {
        var index = Array.IndexOf(args, "--report");
        var path = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(AppContext.BaseDirectory, "test-results.json");
        File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
}
