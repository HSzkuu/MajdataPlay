using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using MajdataPlay;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

internal static partial class Program
{
    static int _assertions;

    static void Main()
    {
        IODeviceLifecycleTests.Run();
        VerifyDeviceHierarchy();
        VerifyInputStateBufferDisconnect();
        VerifyKeyboardMappings();
        VerifyKeyboardSampling();
        VerifyGamepadPressTimes();
        VerifyButtonProtocols();
        VerifyHidFunctionButtonOverlay();
        VerifySharedDaoCapabilities();
        VerifyDaoJudgement();
        VerifyDaoHoldBodyTracking();
        VerifySharedDaoPolling();
        VerifySerialTouchFraming();
        VerifyPipeFraming();
        VerifySerialLedPackets();
        VerifyDaoLedPackets();
        VerifyNproProtocol();
        VerifySharedDeviceFactory();
        VerifyPointerDevices();
        VerifySupplementalDeviceFactory();
        VerifyAudioSampleRingBuffer();
        Console.WriteLine($"IO_VALIDATION_PASSED ({_assertions} assertions)");
    }

    static void Check(bool condition, string message)
    {
        _assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }

    /// <summary>Verifies that a disconnect preserves pending and published edge snapshots.</summary>
    static void VerifyInputStateBufferDisconnect()
    {
        var buffer = new InputStateBuffer(2);
        var states = new bool[2];
        var hadOn = new bool[2];
        var hadOff = new bool[2];
        var press = new long[2];
        var release = new long[2];
        buffer.Publish(new[] { true, true }, 7000);
        buffer.Publish(new[] { false, true }, 7100);
        buffer.Publish(new[] { true, true }, 7150);
        buffer.Clear(7200);
        buffer.OnPreUpdate();
        buffer.CopyTo(states, hadOn, hadOff);
        buffer.CopyToEdgeTicks(press, release);
        Check(!states[0] && !states[1] && hadOn[0] && hadOn[1] && hadOff[0] && hadOff[1],
            "A disconnect before the snapshot preserves pending pulses and releases live state");
        Check(press[0] == 7000 && press[1] == 7000 && release[0] == 7100 && release[1] == 7200,
            "A disconnect dates the release of held channels without replacing their first pending edge times");

        buffer.Publish(new[] { true, true }, 8000);
        buffer.Publish(new[] { false, true }, 8100);
        buffer.OnPreUpdate();
        buffer.Clear(8200);
        buffer.Clear(8300);
        buffer.CopyTo(states, hadOn, hadOff);
        buffer.CopyToEdgeTicks(press, release);
        Check(!buffer.IsCurrentlyOn(1) && !states[0] && states[1] && hadOn[0] && hadOn[1] && hadOff[0] && !hadOff[1],
            "A disconnect after the snapshot releases live state while preserving published edges");
        Check(press[0] == 8000 && press[1] == 8000 && release[0] == 8100 && release[1] == 0,
            "Reading after a disconnect still returns the published edge timestamps");

        buffer.OnPreUpdate();
        buffer.CopyTo(states, hadOn, hadOff);
        buffer.CopyToEdgeTicks(press, release);
        Check(!states[0] && !states[1] && !hadOn[0] && !hadOn[1] && hadOff[0] && hadOff[1] &&
            press[0] == 0 && press[1] == 0 && release[0] == 0 && release[1] == 8200,
            "The next snapshot reports both channels off and dates only the actual disconnect release");
    }

    /// <summary>Verifies that polled gamepad presses are undated while button states and releases are preserved.</summary>
    private static void VerifyGamepadPressTimes()
    {
        var previousGamepad = Gamepad.current;
        var gamepad = new Gamepad();
        Gamepad.current = gamepad;
        try
        {
            var device = new GamepadButtonRingDevice();
            var north = gamepad[GamepadButton.North];
            var left = gamepad[GamepadButton.DpadLeft];
            Span<bool> states = stackalloc bool[12];
            Span<bool> hadOn = stackalloc bool[12];
            Span<bool> hadOff = stackalloc bool[12];
            Span<long> pressTicks = stackalloc long[12];
            Span<long> releaseTicks = stackalloc long[12];

            north.isPressed = true;
            left.isPressed = true;
            device.OnPreUpdate();
            device.ReadButtons(states, hadOn, hadOff);
            device.ReadButtonEdgeTicks(pressTicks, releaseTicks);
            Check(device.IsConnected && states[0] && states[7] && hadOn[0] && hadOn[7],
                "The gamepad publishes mapped button states and their press edges");
            Check(pressTicks[0] == 0 && pressTicks[7] == 0, "Polled gamepad presses have no event timestamp");

            north.isPressed = false;
            device.OnPreUpdate();
            device.ReadButtons(states, hadOn, hadOff);
            device.ReadButtonEdgeTicks(pressTicks, releaseTicks);
            Check(!states[0] && hadOff[0] && releaseTicks[0] > 0 && states[7],
                "The gamepad still publishes releases while retaining held button states");

            Gamepad.current = null;
            device.OnPreUpdate();
            device.ReadButtons(states, hadOn, hadOff);
            device.ReadButtonEdgeTicks(pressTicks, releaseTicks);
            Check(!device.IsConnected && !states[7] && hadOff[7] && releaseTicks[7] > 0,
                "Gamepad disconnect still releases held buttons");
        }
        finally
        {
            Gamepad.current = previousGamepad;
        }
    }

    static void VerifyDeviceHierarchy()
    {
        var implementations = new (Type Device, Type Transport)[]
        {
            (typeof(KeyboardButtonRingDevice), typeof(IODevice)),
            (typeof(RosenButtonRingDevice), typeof(HidDevice)),
            (typeof(YuanButtonRingDevice), typeof(HidDevice)),
            (typeof(DaoCompositeDevice), typeof(HidDevice)),
            (typeof(RosenTouchPanelDevice), typeof(SerialDevice)),
            (typeof(RosenLedDevice), typeof(SerialDevice)),
            (typeof(PipeButtonRingDevice), typeof(IODevice)),
            (typeof(PipeTouchPanelDevice), typeof(IODevice)),
            (typeof(PipeLedDevice), typeof(IODevice)),
        };
        foreach (var (device, transport) in implementations)
        {
            Check(device.BaseType == transport,
                $"{device.Name} derives directly from {transport.Name}, with no capability-specific base class");
            Check(!device.IsAbstract && typeof(IGameDevice).IsAssignableFrom(device),
                $"{device.Name} is a concrete game device exposing capabilities through interfaces");
        }
        Check(!typeof(IGameDevice).IsAssignableFrom(typeof(IODevice)), "IODevice owns transport lifetime independently of game capabilities");
        foreach (var capability in new[] { typeof(IButtonRingDevice), typeof(ITouchPanelDevice), typeof(ILedDevice) })
        {
            Check(capability.IsInterface && typeof(IGameDevice).IsAssignableFrom(capability),
                $"{capability.Name} extends the common game-device interface");
        }
        Check(typeof(InputStateBuffer).IsSealed && !typeof(IODevice).IsAssignableFrom(typeof(InputStateBuffer)),
            "Input state sharing uses composition instead of another device inheritance layer");
    }

    static void CheckThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, message); return; }
        Check(false, message);
    }

    static void VerifyKeyboardMappings()
    {
        Check(!typeof(KeyboardHelper).IsNested && typeof(KeyboardHelper).IsAbstract && typeof(KeyboardHelper).IsSealed,
            "Keyboard mapping and sampling helper is a standalone static class");
        var logicalKeys = new[]
        {
            KeyCode.B1, KeyCode.B2, KeyCode.B3, KeyCode.B4,
            KeyCode.B5, KeyCode.B6, KeyCode.B7, KeyCode.B8,
            KeyCode.Test, KeyCode.SelectP1, KeyCode.Service, KeyCode.SelectP2,
        };
        var physicalKeys = new[]
        {
            Key.W, Key.E, Key.D, Key.C, Key.X, Key.Z, Key.A, Key.Q,
            Key.Numpad9, Key.NumpadMultiply, Key.Numpad7, Key.Numpad3,
        };
        var gamepadButtons = new[]
        {
            GamepadButton.North, GamepadButton.East, GamepadButton.South, GamepadButton.West,
            GamepadButton.DpadUp, GamepadButton.DpadRight, GamepadButton.DpadDown, GamepadButton.DpadLeft,
            GamepadButton.LeftShoulder, GamepadButton.RightShoulder, GamepadButton.LeftStick, GamepadButton.RightStick,
        };
        Check(KeyboardHelper.GameButtonCount == 8 && KeyboardHelper.ButtonBindings.Length == 12,
            "Mapping distinguishes eight game buttons and four function buttons");
        for (var i = 0; i < logicalKeys.Length; i++)
        {
            var logicalKey = logicalKeys[i];
            Check(KeyboardHelper.ButtonBindings[i] == logicalKey && KeyboardHelper.GetBindingKey((ButtonZone)i) == logicalKey,
                $"ButtonZone index {i} and sampler bindings agree on {logicalKey}");
            Check(KeyboardHelper.ToUnityKeyCode(logicalKey) == physicalKeys[i], $"{logicalKey} keeps its physical keyboard binding");
            Check(KeyboardHelper.ToGamepadButton(logicalKey) == gamepadButtons[i], $"{logicalKey} keeps its gamepad binding");
        }
        CheckThrows<ArgumentOutOfRangeException>(() => KeyboardHelper.GetBindingKey((ButtonZone)(-1)), "Negative button zone rejected");
        CheckThrows<ArgumentOutOfRangeException>(() => KeyboardHelper.GetBindingKey((ButtonZone)12), "Out-of-range button zone rejected");
        CheckThrows<ArgumentOutOfRangeException>(() => KeyboardHelper.ToUnityKeyCode((KeyCode)12), "Unknown keyboard binding rejected");
        CheckThrows<ArgumentOutOfRangeException>(() => KeyboardHelper.ToGamepadButton((KeyCode)12), "Unknown gamepad binding rejected");
    }

    static void VerifyKeyboardSampling()
    {
        Check(!typeof(KeyboardButtonRingDevice).IsNested && typeof(KeyboardButtonRingDevice).Namespace == "MajdataPlay.IO",
            "Keyboard device is standalone rather than nested under InputManager");
        var previousKeyboard = Keyboard.current;
        var previousPolling = MajEnv.SystemSettings.IO.InputDevice.ButtonRing.PollingRateMs;
        try
        {
            var keyboard = new Keyboard();
            Keyboard.current = keyboard;
            var device = new KeyboardButtonRingDevice();
            MajEnv.SystemSettings.IO.InputDevice.ButtonRing.PollingRateMs = 17;
            var interval = (TimeSpan)typeof(KeyboardButtonRingDevice).GetProperty("PollingInterval", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(device)!;
            Check(interval.TotalMilliseconds == 17, "Standalone keyboard reads polling settings without InputManager state");
            keyboard[Key.W].isPressed = true;
            keyboard[Key.Numpad3].isPressed = true;
            device.Tick();
            Check(device.IsButtonCurrentlyOn(0) && device.IsButtonCurrentlyOn(11), "Keyboard samples ring and function keys using shared mappings");
            keyboard[Key.W].isPressed = false;
            device.Tick();
            device.OnPreUpdate();
            var states = new bool[12]; var hadOn = new bool[12]; var hadOff = new bool[12];
            device.ReadButtons(states, hadOn, hadOff);
            Check(!states[0] && hadOn[0] && hadOff[0], "Keyboard press/release pulse survives between snapshots");
            Check(states[11] && hadOn[11] && !hadOff[11], "Keyboard function key is retained in frame state");
            device.ReadButtons(states, hadOn, hadOff);
            Check(hadOn[0] && hadOff[0], "Repeated keyboard reads preserve latched frame events");
            device.OnPreUpdate();
            device.ReadButtons(states, hadOn, hadOff);
            Check(!hadOn[0] && !hadOff[0], "Next keyboard frame clears consumed pulses");
            Keyboard.current = null;
            device.Tick();
            device.OnPreUpdate();
            device.ReadButtons(states, hadOn, hadOff);
            Check(!states[11] && hadOff[11] && !KeyboardHelper.IsKeyDown(KeyCode.B1),
                "Unavailable keyboard releases held keys safely");

            Keyboard.current = keyboard;
            keyboard[Key.W].isPressed = true;
            keyboard[Key.Numpad9].isPressed = true;
            var overlay = new bool[12];
            overlay[9] = true;
            KeyboardHelper.ReadFunctionButtons(overlay);
            Check(!overlay[0] && overlay[8] && overlay[9] && overlay[11],
                "Function overlay merges mapped function keys and preserves hardware input without sampling ring keys");
            device.Tick();
            device.DisconnectForTest();
            Check(!device.IsButtonCurrentlyOn(0) && !device.IsButtonCurrentlyOn(11), "Keyboard disconnect releases live state");
        }
        finally
        {
            Keyboard.current = previousKeyboard;
            MajEnv.SystemSettings.IO.InputDevice.ButtonRing.PollingRateMs = previousPolling;
        }
    }

    static void VerifyButtonProtocols()
    {
        foreach (var player in new[] { 1, 2 })
        {
            IODetector.PlayerIndex = player;
            var device = new RosenButtonRingDevice();
            var report = new byte[player == 1 ? 31 : 33];
            Array.Fill(report, byte.MaxValue);
            var first = player == 1 ? 29 : 31;
            report[first] &= 0xFB;
            device.Feed(report);
            device.Feed(report.AsSpan(0, report.Length - 1));
            Check(device.IsButtonCurrentlyOn(0), $"General P{player} accepts minimum report size and ignores shorter packets");
            device.OnPreUpdate();
            var state = new bool[12]; var on = new bool[12]; var off = new bool[12];
            device.ReadButtons(state, on, off);
            Check(state[0] && on[0] && !off[0], $"General P{player} BA1 active-low mapping");
            for (var i = 1; i < 8; i++) Check(!state[i], $"General P{player} other button {i}");
        }
        IODetector.PlayerIndex = 1;

        var yuan = new YuanButtonRingDevice();
        var yuanReport = new byte[14];
        yuanReport[5] = 1;
        yuan.Feed(yuanReport);
        yuanReport[5] = 0;
        yuan.Feed(yuanReport);
        yuan.OnPreUpdate();
        var states = new bool[12]; var hadOn = new bool[12]; var hadOff = new bool[12];
        yuan.ReadButtons(states, hadOn, hadOff);
        Check(!states[0] && hadOn[0] && hadOff[0], "Yuan pulse between frames retains both edges");
        yuan.ReadButtons(states, hadOn, hadOff);
        Check(hadOn[0] && hadOff[0], "Repeated capability reads do not consume frame edges");
        yuan.OnPreUpdate();
        yuan.ReadButtons(states, hadOn, hadOff);
        Check(!hadOn[0] && !hadOff[0], "Edges clear exactly on the next frame snapshot");
        yuanReport[5] = 1;
        yuan.Feed(yuanReport);
        yuan.Feed(new byte[2]);
        Check(yuan.IsButtonCurrentlyOn(0), "Truncated reports leave latest input unchanged");
        yuan.DisconnectForTest();
        yuan.OnPreUpdate();
        yuan.ReadButtons(states, hadOn, hadOff);
        Check(!states[0], "Disconnect releases pressed buttons");
    }

    static void VerifyHidFunctionButtonOverlay()
    {
        var previousKeyboard = Keyboard.current;
        var keyboard = new Keyboard();
        Keyboard.current = keyboard;
        var devices = new (IODevice Device, byte[] Report, int TestByte, byte TestMask)[]
        {
            (new RosenButtonRingDevice(), new byte[31], 30, 2),
            (new YuanButtonRingDevice(), new byte[14], 11, 1),
            (new DaoCompositeDevice(false), new byte[8], 7, 4),
        };
        try
        {
            foreach (var (device, report, testByte, testMask) in devices)
            {
                var capability = (IButtonRingDevice)device;
                keyboard[Key.Numpad9].isPressed = true;
                device.Feed(report);
                Check(capability.IsButtonCurrentlyOn(8), $"{device.GetType().Name} merges keyboard function input");
                keyboard[Key.Numpad9].isPressed = false;
                device.Feed(report);
                Check(!capability.IsButtonCurrentlyOn(8), $"{device.GetType().Name} releases keyboard function input");
                report[testByte] |= testMask;
                device.Feed(report);
                Check(capability.IsButtonCurrentlyOn(8), $"{device.GetType().Name} retains hardware function input");
            }
        }
        finally { Keyboard.current = previousKeyboard; }
    }

    static void VerifySharedDaoCapabilities()
    {
        var device = new DaoCompositeDevice(false);
        Check(device is IButtonRingDevice && device is ITouchPanelDevice && device is ILedDevice,
            "One Dao instance exposes all three capabilities");
        var report = new byte[8];
        report[1] = 1;
        report[3] = 2;
        report[5] = 128;
        report[6] = 128;
        report[7] = 5;
        device.Feed(report);
        device.Feed(new byte[7]);
        Check(device.IsButtonCurrentlyOn(7) && device.IsSensorCurrentlyOn(33), "Truncated Dao reports preserve both capabilities");
        device.OnPreUpdate();
        var buttons = new bool[12]; var buttonOn = new bool[12]; var buttonOff = new bool[12];
        var touch = new bool[35]; var touchOn = new bool[35]; var touchOff = new bool[35];
        device.ReadButtons(buttons, buttonOn, buttonOff);
        device.ReadTouchPanel(touch, touchOn, touchOff);
        Check(buttons[7] && buttons[8] && buttons[10], "Dao button and function bit mapping");
        Check(touch[0] && touch[17] && touch[33] && !touch[34], "Dao touch A/C/E and reserved bit mapping");
        Check(buttonOn[7] && touchOn[33], "One snapshot publishes both capability edges");
        device.ReadButtons(buttons, buttonOn, buttonOff);
        Check(buttonOn[7], "Touch capability read does not consume button edges");
        device.DisconnectForTest();
        device.OnPreUpdate();
        device.ReadButtons(buttons, buttonOn, buttonOff);
        device.ReadTouchPanel(touch, touchOn, touchOff);
        Check(!buttons[7] && !touch[33], "Shared disconnect releases both capabilities");
    }

    /// <summary>Verifies report sampling, independent center edges and the cabinet grade boundaries.</summary>
    private static void VerifyDaoJudgement()
    {
        const ulong center = 1UL << 16;
        const ulong e8 = 1UL << 32;
        var device = new DaoCompositeDevice(false);
        var report = new byte[8];

        report[3] = 1;
        device.Feed(report);
        report[3] = 0;
        device.Feed(report);
        device.OnPreUpdate();
        Check(device.GameplayTouch.Current == center && device.GameplayTouch.Held == 0 && device.GameplayTouch.Pressed == 0,
            "A press and release between game frames survives until the arcade sample");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == center && device.GameplayTouch.Pressed == center && device.GameplayTouch.Current == center,
            "An empty frame publishes staged edges while preserving filtered levels");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == center && device.GameplayTouch.Pressed == 0 && device.GameplayTouch.Current == center,
            "Subsequent empty frames keep filtered levels without re-emitting edges");
        device.Feed(report);
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == center && device.GameplayTouch.Pressed == 0 && device.GameplayTouch.Current == 0,
            "A release report updates the filtered level without clearing the staged previous frame");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == 0 && device.GameplayTouch.Pressed == 0 && device.GameplayTouch.Current == 0,
            "The released state reaches gameplay on the next frame");
        device.DisconnectForTest();
        device.OnPreUpdate();

        VerifyDaoTouchSequence(new byte[][] { new byte[] { 1 }, new byte[] { 1, 0 }, new byte[] { 0 }, new byte[] { 1 }, new byte[] { 1 } },
            new bool[] { true, true, false, false, true },
            "Multi-report batch [1] -> [1,0] -> [0] -> [1] -> [1] preserves ON accumulation and rebound suppression");
        VerifyDaoTouchSequence(new byte[][] { new byte[] { 1, 0 }, Array.Empty<byte>(), new byte[] { 0 }, new byte[] { 1 }, new byte[] { 1 } },
            new bool[] { true, true, false, false, true },
            "Empty-frame sequence [1,0] -> none -> [0] -> [1] -> [1] keeps history until the next report");

        report[3] = 1;
        report[5] = 128;
        device.Feed(report);
        device.OnPreUpdate();
        Check(device.GameplayTouch.Current == (center | e8) && device.GameplayTouch.Pressed == 0,
            "Hold bodies see current levels while slide levels and head edges are staged");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == (center | e8) && device.GameplayTouch.Pressed == (center | e8),
            "The next game frame exposes the center and E8 in logical order");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == (center | e8) && device.GameplayTouch.Pressed == 0,
            "No new report holds state without repeating the previous edge");

        report[3] = 3;
        device.Feed(report);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == (center | e8) && device.GameplayTouch.Pressed == center,
            "C2 generates an edge even when C1 is held");

        report[5] = 0;
        device.Feed(report);
        device.OnPreUpdate();
        device.OnPreUpdate();
        report[5] = 128;
        device.Feed(report);
        device.OnPreUpdate();
        Check(device.GameplayTouch.Current == center, "On-off-on suppression advances on reports, not empty game frames");
        device.OnPreUpdate();
        Check(device.GameplayTouch.Pressed == 0, "The suppressed E8 rebound produces no click");
        device.Feed(report);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(device.GameplayTouch.Pressed == e8, "A sustained E8 press is accepted on the next report");
        device.DisconnectForTest();
        device.OnPreUpdate();
        Check(device.GameplayTouch.Held == 0 && device.GameplayTouch.Current == 0 && device.GameplayTouch.Pressed == 0,
            "Disconnect drops all sampled and staged touch input");

        Check(DaoNoteJudgement.JudgeTap(-50, false) == JudgeGrade.FastPerfect3rd &&
            DaoNoteJudgement.JudgeTap(50, false) == JudgeGrade.LatePerfect3rd &&
            DaoNoteJudgement.JudgeTap(150, true) == JudgeGrade.Perfect &&
            DaoNoteJudgement.JudgeTap(151, true) == JudgeGrade.Miss,
            "Tap and EX use asymmetric comparisons at their early and late boundaries");
        Check(DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1, 0.33f, true) == JudgeGrade.LatePerfect2nd &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1, 0.331f, true) == JudgeGrade.LateGreat &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.LateGood, 1, 0.5f, true) == JudgeGrade.LateGood &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 1, 0, true) == JudgeGrade.LateGood &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 1, 0, false) == JudgeGrade.Miss,
            "Hold release buckets use the cabinet rounding and downgrade rules");
        Check(DaoNoteJudgement.JudgeHold(JudgeGrade.FastGreat3rd, 1, 0.50f, true) == JudgeGrade.FastGreat &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.FastGood, 1, 0.50f, true) == JudgeGrade.FastGood &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.FastGreat3rd, 1, 0.671f, true) == JudgeGrade.FastGood,
            "Fast Great 3 remains Great in the middle release bucket only");
        Check(DaoNoteJudgement.JudgeSlide(-260, 0) == JudgeGrade.FastGreat &&
            DaoNoteJudgement.JudgeSlide(260, 0) == JudgeGrade.Perfect &&
            DaoNoteJudgement.JudgeSlide(651, 4000) == JudgeGrade.Miss,
            "Slide Critical extension is shifted, with the cabinet fallback table and cap");
        Check(!DaoNoteJudgement.CanSkipSlideArea(3, 2, false, 0) &&
            DaoNoteJudgement.CanSkipSlideArea(3, 2, true, 0) &&
            DaoNoteJudgement.CanSkipSlideArea(4, 2, false, 0) &&
            !DaoNoteJudgement.CanSkipSlideArea(6, 3, false, 4),
            "Short slide endpoints and V slide checkpoints restrict lookahead");
        Check(!DaoNoteJudgement.CanSkipSlideArea(3, 2, false, 0) &&
            DaoNoteJudgement.CanSkipSlideArea(3, 2, true, 0) &&
            DaoNoteJudgement.CanSkipSlideArea(3, 2, false, 0, isFan: true) &&
            !DaoNoteJudgement.CanSkipSlideArea(3, 1, true, 0, isFan: true),
            "Short connected paths protect the final area while fan lanes permit adjacent lookahead");
    }

    /// <summary>Replays per-frame HID report batches on A1 and checks the filtered current level each frame.</summary>
    /// <param name="batches">The report bit values delivered in each sampling interval; an empty array represents no report.</param>
    /// <param name="expectedCurrent">The expected filtered level after each frame's sampling.</param>
    /// <param name="message">The assertion context shown on mismatch.</param>
    private static void VerifyDaoTouchSequence(byte[][] batches, bool[] expectedCurrent, string message)
    {
        var device = new DaoCompositeDevice(false);
        var report = new byte[8];
        for (var i = 0; i < batches.Length; i++)
        {
            foreach (var level in batches[i])
            {
                report[1] = level;
                device.Feed(report);
            }
            device.OnPreUpdate();
            var actual = (device.GameplayTouch.Current & 1UL) != 0;
            Check(actual == expectedCurrent[i], $"{message} (frame {i + 1}: expected {expectedCurrent[i]}, got {actual})");
        }
        device.DisconnectForTest();
        device.OnPreUpdate();
        Check(device.GameplayTouch.Current == 0 && device.GameplayTouch.Held == 0 && device.GameplayTouch.Pressed == 0,
            $"{message} (disconnect clears state)");
        report[1] = 1;
        device.Feed(report);
        device.OnPreUpdate();
        Check((device.GameplayTouch.Current & 1UL) != 0 && device.GameplayTouch.Pressed == 0,
            $"{message} (reconnect accepts a fresh press without stale history)");
    }

    /// <summary>Verifies cabinet hold and touch-hold body release accumulation, grace windows, pre-press, tail grace and jitter.</summary>
    private static void VerifyDaoHoldBodyTracking()
    {
        const float frameSec = 1f / 60f;
        static void AssertNear(float actual, float expected, string message) =>
            Check(MathF.Abs(actual - expected) < 1e-4f, $"{message} (expected {expected:F6}, got {actual:F6})");

        // 1. Effective body 1,000 ms, Critical head, activated, released exactly 330 ms ending released (no extra end frame).
        {
            var holding = false;
            var activated = true;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            DaoNoteJudgement.AdvanceHoldBody(true, true, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            // 33 frames of 10 ms released inside effective body, then 12 frames of 16.667 ms released in tail ignore.
            for (var i = 0; i < 33; i++)
            {
                DaoNoteJudgement.AdvanceHoldBody(true, false, true, 0.01f, false,
                    ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            }
            for (var i = 0; i < 12; i++)
            {
                DaoNoteJudgement.AdvanceHoldBody(true, false, false, frameSec, false,
                    ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            }
            AssertNear(total, 0.33f, "Released hold ending in tail ignore does not accumulate outside effective body");
            Check(!holding, "Hold ends in released state");
            Check(DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, total, activated) == JudgeGrade.LatePerfect2nd,
                "1000 ms body with exactly 330 ms release grades as LatePerfect2nd");
            Check(DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, total + frameSec, activated) == JudgeGrade.LateGreat,
                "An extra 16.667 ms frame would wrongly downgrade 330 ms release to LateGreat");
        }

        // 2. Both sides of 0%, 33%, 67%, 95% release boundaries.
        Check(DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0f, true) == JudgeGrade.Perfect &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0.0001f, true) == JudgeGrade.LatePerfect2nd &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0.330f, true) == JudgeGrade.LatePerfect2nd &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0.331f, true) == JudgeGrade.LateGreat &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0.670f, true) == JudgeGrade.LateGreat &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, 1f, 0.671f, true) == JudgeGrade.LateGood &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 1f, 0.950f, true) == JudgeGrade.LateGood &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 1f, 0.951f, true) == JudgeGrade.Miss,
            "Hold release boundaries match on both sides of 0%, 33%, 67%, and 95%");

        // 3. Two-frame recovery vs third-frame backfill (standalone frame grace).
        {
            var holding = true;
            var activated = true;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            Check(DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Release frame 1 stays forgiven");
            Check(DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Release frame 2 stays forgiven");
            Check(DaoNoteJudgement.AdvanceHoldBody(true, true, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Re-pressing on frame 3 recovers without penalty");
            AssertNear(total, 0f, "Two-frame release recovery adds zero release time");
            AssertNear(pending, 0f, "Recovery clears pending release buffer");

            DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            Check(!DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Third consecutive released frame ends grace");
            AssertNear(total, 3 * frameSec, "Third released frame backfills frames 1-2 plus frame 3");
        }

        // 4. Head timeout and pre-press before head judgment (including short effective body).
        {
            var holding = false;
            var activated = false;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            // Pre-pressed while head not judged yet (e.g. 100..140 ms body before 150 ms head timeout).
            for (var i = 0; i < 4; i++)
            {
                Check(!DaoNoteJudgement.AdvanceHoldBody(false, true, true, 0.01f, false,
                    ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                    "Pre-press before head judgment is not recognized as holding");
            }
            Check(!activated, "Pre-press before head judgment cannot activate the hold");
            AssertNear(total, 0.04f, "Effective body accumulates release time while head is unjudged");
            // After head times out as Miss, holding in tail ignore activates but 100% of 40 ms body was missed.
            Check(DaoNoteJudgement.AdvanceHoldBody(true, true, false, 0.01f, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Holding after head timeout is recognized");
            Check(DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 0.04f, total, activated) == JudgeGrade.Miss,
                "100% released effective body with Miss head remains Miss even if held during tail ignore");
        }

        // 5. Head timeout with recovery during a longer body vs never pressed.
        {
            var holding = false;
            var activated = false;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            // 50 ms before head timeout inside body, then pressed for the remaining 950 ms.
            for (var i = 0; i < 5; i++)
            {
                DaoNoteJudgement.AdvanceHoldBody(false, true, true, 0.01f, false,
                    ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            }
            DaoNoteJudgement.AdvanceHoldBody(true, true, true, 0.01f, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            Check(activated && DaoNoteJudgement.JudgeHold(JudgeGrade.Miss, 1f, total, activated) == JudgeGrade.LateGood,
                "Holding after head timeout on a long hold upgrades Miss head to LateGood");
        }

        // 6. Tail grace: release 1 frame before tail ignore, stay released vs re-press inside tail ignore.
        {
            var holding = true;
            var activated = true;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            DaoNoteJudgement.AdvanceHoldBody(true, false, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            Check(!DaoNoteJudgement.AdvanceHoldBody(true, false, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Third released frame inside tail ignore expires grace");
            AssertNear(total, frameSec, "Tail-ignore backfill commits only the 1 frame released inside effective body");

            holding = true;
            releasedFrames = 0;
            graceElapsed = 0f;
            pending = 0f;
            total = 0f;
            DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            DaoNoteJudgement.AdvanceHoldBody(true, true, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            AssertNear(total, 0f, "Re-pressing in tail ignore within 2 frames forgives the buffered body release");
        }

        // 7. Head-ignore release consumes grace before entering body (applies to both Hold 100 ms and TouchHold 250 ms).
        {
            var holding = true;
            var activated = true;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            DaoNoteJudgement.AdvanceHoldBody(true, false, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            DaoNoteJudgement.AdvanceHoldBody(true, false, false, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total);
            Check(!DaoNoteJudgement.AdvanceHoldBody(true, false, true, frameSec, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Two released frames in head ignore leave no grace upon entering effective body");
            AssertNear(total, frameSec, "Only the frame inside effective body is added when head-ignore grace expires");
        }

        // 8. Short hold (effective body <= 0) keeps head grade.
        Check(DaoNoteJudgement.JudgeHold(JudgeGrade.FastGreat, 0f, 0f, true) == JudgeGrade.FastGreat &&
            DaoNoteJudgement.JudgeHold(JudgeGrade.Perfect, -0.05f, 0f, true) == JudgeGrade.Perfect,
            "Short hold with non-positive effective body keeps head grade");

        // 9. Frame duration jitter under both standalone frame grace and Android time grace.
        {
            var holding = true;
            var activated = true;
            var releasedFrames = 0;
            var graceElapsed = 0f;
            var pending = 0f;
            var total = 0f;
            Check(DaoNoteJudgement.AdvanceHoldBody(true, false, true, 0.010f, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Standalone jitter frame 1 forgiven");
            Check(DaoNoteJudgement.AdvanceHoldBody(true, false, true, 0.025f, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Standalone jitter frame 2 forgiven");
            Check(!DaoNoteJudgement.AdvanceHoldBody(true, false, true, 0.018f, false,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Standalone jitter frame 3 backfills");
            AssertNear(total, 0.053f, "Standalone jitter backfills exact variable frame durations");

            holding = true;
            releasedFrames = 0;
            graceElapsed = 0f;
            pending = 0f;
            total = 0f;
            const float hz120 = 1f / 120f;
            for (var i = 0; i < 4; i++)
            {
                Check(DaoNoteJudgement.AdvanceHoldBody(true, false, true, hz120, true,
                    ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                    $"Android 120Hz frame {i + 1} stays within 33.33 ms grace");
            }
            Check(!DaoNoteJudgement.AdvanceHoldBody(true, false, true, hz120, true,
                ref holding, ref activated, ref releasedFrames, ref graceElapsed, ref pending, ref total),
                "Android 120Hz frame 5 expires 33.33 ms grace");
            AssertNear(total, 5 * hz120, "Android time grace backfills exact accumulated body release time");
        }
    }

    static void VerifySharedDaoPolling()
    {
        var input = MajEnv.SystemSettings.IO.InputDevice;
        var led = MajEnv.SystemSettings.IO.OutputDevice.Led;
        input.ButtonRing.Enable = true;
        input.TouchPanel.Enable = true;
        input.ButtonRing.PollingRateMs = 100;
        input.TouchPanel.PollingRateMs = 50;
        led.RefreshRateMs = 16;
        static double PollingMs(DaoCompositeDevice device) =>
            ((TimeSpan)typeof(DaoCompositeDevice).GetProperty("PollingInterval", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(device)!).TotalMilliseconds;
        Check(PollingMs(new DaoCompositeDevice(true)) == 50, "Combined Dao input polling follows the input devices independently of LEDs");
        input.TouchPanel.Enable = false;
        Check(PollingMs(new DaoCompositeDevice(false)) == 100, "Button-only Dao uses button polling rate");
        input.ButtonRing.Enable = false;
        input.TouchPanel.Enable = true;
        Check(PollingMs(new DaoCompositeDevice(false)) == 50, "Touch-only Dao uses touch polling rate");
        input.TouchPanel.Enable = false;
        Check(PollingMs(new DaoCompositeDevice(true)) == 16, "LED-only Dao follows the LED refresh interval");
        input.ButtonRing.Enable = true;
        input.TouchPanel.Enable = true;
        input.ButtonRing.PollingRateMs = 0;
        input.TouchPanel.PollingRateMs = 0;
        led.RefreshRateMs = 0;
    }

    static void VerifySerialTouchFraming()
    {
        var device = new RosenTouchPanelDevice();
        var pressed = new byte[] { (byte)'(', 1, 0, 0, 0, 0, 0, 16, (byte)')' };
        var released = new byte[] { (byte)'(', 0, 0, 0, 0, 0, 0, 0, (byte)')' };
        device.Feed(new byte[] { 4, 7, 9 });
        device.Feed(pressed.AsSpan(0, 4));
        Check(!device.IsSensorCurrentlyOn(0), "Incomplete serial report is not published");
        device.Feed(pressed.AsSpan(4));
        Check(device.IsSensorCurrentlyOn(0) && device.IsSensorCurrentlyOn(34), "Fragmented serial report mapping");
        device.Feed(released);
        device.OnPreUpdate();
        var states = new bool[35]; var hadOn = new bool[35]; var hadOff = new bool[35];
        device.ReadTouchPanel(states, hadOn, hadOff);
        Check(!states[0] && hadOn[0] && hadOff[0], "Serial press and release retain both edges");
        var batch = new byte[18];
        pressed.CopyTo(batch, 0); released.CopyTo(batch, 9);
        device.Feed(batch);
        device.OnPreUpdate();
        device.ReadTouchPanel(states, hadOn, hadOff);
        Check(!states[34] && hadOn[34] && hadOff[34], "Multiple serial frames in one read retain all transitions");
        device.Feed(new byte[] { (byte)'(', 0, 0, 0, (byte)'(', 1, 0, 0, 0 });
        device.Feed(new byte[] { 0, 0, 0, (byte)')' });
        Check(device.IsSensorCurrentlyOn(0), "Serial parser resynchronizes after a corrupt frame");
        device.DisconnectForTest();
        Check(!device.IsSensorCurrentlyOn(0), "Serial disconnect releases live state");
    }

    static byte[] BuildPipeReport(ulong mask)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, mask);
        var packet = new PipePacket { Type = PipePacketType.Report, Length = 8, Payload = payload };
        var data = new byte[PipePacket.PACKET_HEADER_LENGTH + 8];
        packet.Write(data);
        return data;
    }

    static void VerifyPipeFraming()
    {
        var touch = new PipeTouchPanelDevice();
        var pressed = BuildPipeReport(1UL | (1UL << 34));
        var released = BuildPipeReport(0);
        for (var i = 0; i < pressed.Length - 1; i++)
        {
            touch.Feed(pressed.AsSpan(i, 1));
            Check(!touch.IsSensorCurrentlyOn(0), "Pipe fragmented frame waits for complete payload");
        }
        touch.Feed(pressed.AsSpan(pressed.Length - 1));
        Check(touch.IsSensorCurrentlyOn(0) && touch.IsSensorCurrentlyOn(34), "Pipe fragmented frame preserves all sensor bits");
        var batch = new byte[pressed.Length + released.Length];
        released.CopyTo(batch, 0); pressed.CopyTo(batch, released.Length);
        touch.Feed(batch);
        touch.OnPreUpdate();
        var states = new bool[35]; var on = new bool[35]; var off = new bool[35];
        touch.ReadTouchPanel(states, on, off);
        Check(states[0] && on[0] && off[0], "Pipe concatenated release/press retains both edges");
        touch.DisconnectForTest();
        touch.OnPreUpdate();
        touch.ReadTouchPanel(states, on, off);
        Check(!states[0] && off[0], "Pipe disconnect releases sensor state");

        var buttons = new PipeButtonRingDevice();
        var report = BuildPipeReport(1UL << 11);
        buttons.Feed(new byte[] { 0x88, 0x48 });
        buttons.Feed(report);
        buttons.OnPreUpdate();
        var buttonStates = new bool[12]; var buttonOn = new bool[12]; var buttonOff = new bool[12];
        buttons.ReadButtons(buttonStates, buttonOn, buttonOff);
        Check(buttonStates[11] && buttonOn[11], "Pipe parser recovers synchronization and maps function buttons");
        buttons.Feed(released.AsSpan(0, 8));
        Check(buttons.IsButtonCurrentlyOn(11), "Partial pipe release does not publish early");
        buttons.Feed(released.AsSpan(8));
        Check(!buttons.IsButtonCurrentlyOn(11), "Fragmented pipe release is published when complete");
    }

    static void VerifySerialLedPackets()
    {
        Span<byte> packet = stackalloc byte[10];
        RosenLedDevice.BuildSetColorPacket(packet, 7, new Color(1, .5f, .25f), .5f);
        Check(packet[0] == 0xE0 && packet[4] == 0x31 && packet[5] == 7, "Serial LED command header and index");
        Check(packet[6] == 127 && packet[7] == 63 && packet[8] == 31, "Serial LED brightness and RGB encoding");
        Check(packet[9] == 44, "Serial LED additive checksum wraps to byte");
        var device = new RosenLedDevice();
        var colors = new Color[8];
        device.WriteLeds(colors, 255);
        device.Tick();
        Check(device.Transport.Writes.Count == 9, "First serial output writes all 8 LEDs and flushes");
        device.Tick();
        Check(device.Transport.Writes.Count == 9, "Unchanged serial output is throttled");
        colors[7] = new Color(1, 0, 0);
        device.WriteLeds(colors, 255);
        device.Tick();
        Check(device.Transport.Writes.Count == 11 && device.Transport.Writes[9][5] == 7,
            "Changed eighth LED writes only its command and flush");
        device.ReconnectForTest();
        device.Tick();
        Check(device.Transport.Writes.Count == 20, "Serial reconnect replays all 8 LEDs");
    }

    static void VerifySharedDeviceFactory()
    {
        var input = MajEnv.SystemSettings.IO.InputDevice;
        var output = MajEnv.SystemSettings.IO.OutputDevice;
        var previousButtonConnection = IODetector.ButtonRingHidConnInfo;
        var previousLedConnection = IODetector.LedDeviceHidConnInfo;
        var previousManufacturer = IODetector.DeviceManufacturer;
        var previousButtonEnabled = input.ButtonRing.Enable;
        var previousTouchEnabled = input.TouchPanel.Enable;
        var previousLedEnabled = output.Led.Enable;
        var previousButtonPolling = input.ButtonRing.PollingRateMs;
        var previousTouchPolling = input.TouchPanel.PollingRateMs;
        var previousLedRefresh = output.Led.RefreshRateMs;
        try
        {
            input.ButtonRing.PollingRateMs = 100;
            input.TouchPanel.PollingRateMs = 100;
            output.Led.RefreshRateMs = 100;
            input.ButtonRing.Enable = true;
            input.TouchPanel.Enable = true;
            output.Led.Enable = true;
            IODetector.DeviceManufacturer = MajdataPlay.Settings.DeviceManufacturerOption.Dao;
            IODetector.ButtonRingHidConnInfo = new()
            {
                VendorId = 0x1234, ProductId = 0x5678, DeviceName = "button settings",
                Exclusice = false, OpenPriority = 1,
            };
            IODetector.LedDeviceHidConnInfo = new()
            {
                VendorId = 0x4321, ProductId = 0x8765, DeviceName = "LED settings",
                Exclusice = true, OpenPriority = 2,
            };
            ResetDeviceFactory();
            var createdBefore = HidDevice.CreatedCount;
            GameDeviceManager.Init();
            Check(HidDevice.CreatedCount == createdBefore + 1 && RegisteredDeviceCount() == 1,
                "Different Dao connection and open options still create exactly one physical device");
            Check(ReferenceEquals(GameDeviceManager.ButtonRing, GameDeviceManager.TouchPanel), "Factory shares Dao buttons and touch on one instance");
            Check(ReferenceEquals(GameDeviceManager.ButtonRing, GameDeviceManager.LedDevice), "Factory shares Dao LED despite different connection options");
            var device = (DaoCompositeDevice)GameDeviceManager.ButtonRing!;
            Check(device.Connection.Equals(IODetector.ButtonRingHidConnInfo), "Combined Dao uses input connection settings");
            Check(SpinWait.SpinUntil(() => device.ReadCount > 0 && device.Transport.WriteCount > 0, 2000),
                "Combined Dao performs input reads and LED writes");
            Check(device.ConnectCount == 1, "Combined Dao opens its HID connection once");
            using (var writing = new ManualResetEventSlim())
            using (var releaseWrite = new ManualResetEventSlim())
            {
                device.Transport.BeforeWrite = () =>
                {
                    writing.Set();
                    releaseWrite.Wait(TimeSpan.FromSeconds(5));
                };
                var previousWrites = device.Transport.WriteCount;
                try
                {
                    device.WriteLeds(new Color[8], 63);
                    Check(writing.Wait(2000), "An LED change starts the separate writer");
                    var readsWhileBlocked = device.ReadCount;
                    Check(SpinWait.SpinUntil(() => device.ReadCount > readsWhileBlocked, 2000),
                        "A blocked LED write does not pause HID input reads");
                }
                finally
                {
                    device.Transport.BeforeWrite = null;
                    releaseWrite.Set();
                    if (writing.IsSet)
                    {
                        Check(SpinWait.SpinUntil(() => device.Transport.WriteCount > previousWrites, 2000),
                            "The blocked LED report completes after release");
                    }
                }
            }
            var report = new byte[8];
            report[1] = 1;
            report[6] = 1;
            device.Feed(report);
            GameDeviceManager.OnPreUpdate();
            var buttons = new bool[12]; var on = new bool[12]; var off = new bool[12];
            var sensors = new bool[35]; var sensorOn = new bool[35]; var sensorOff = new bool[35];
            device.ReadButtons(buttons, on, off);
            device.ReadTouchPanel(sensors, sensorOn, sensorOff);
            Check(buttons[0] && on[0] && sensors[0] && sensorOn[0], "Factory snapshots a shared device once without clearing its first-frame edges");
            GameDeviceManager.Init();
            Check(ReferenceEquals(GameDeviceManager.ButtonRing, device) && HidDevice.CreatedCount == createdBefore + 1,
                "Factory initialization is idempotent");
            ResetDeviceFactory();

            input.ButtonRing.Enable = false;
            input.TouchPanel.Enable = false;
            createdBefore = HidDevice.CreatedCount;
            GameDeviceManager.Init();
            Check(GameDeviceManager.ButtonRing == null && GameDeviceManager.TouchPanel == null,
                "LED-only Dao does not register disabled input capabilities");
            var ledOnly = GameDeviceManager.LedDevice as DaoCompositeDevice;
            Check(ledOnly != null && HidDevice.CreatedCount == createdBefore + 1 && RegisteredDeviceCount() == 1,
                "LED-only Dao uses the same concrete combined device with one instance");
            Check(ledOnly!.Connection.Equals(IODetector.LedDeviceHidConnInfo), "LED-only Dao preserves LED connection settings");
            Check(SpinWait.SpinUntil(() => ledOnly.Transport.WriteCount > 0, 2000), "LED-only Dao sends output");
            ResetDeviceFactory();
            Check(ledOnly.ReadCount == 0 && ledOnly.ConnectCount == 1, "LED-only Dao opens once without reading input");

            input.ButtonRing.Enable = true;
            input.TouchPanel.Enable = true;
            output.Led.Enable = false;
            createdBefore = HidDevice.CreatedCount;
            GameDeviceManager.Init();
            var inputOnly = (DaoCompositeDevice)GameDeviceManager.ButtonRing!;
            Check(GameDeviceManager.LedDevice == null && ReferenceEquals(inputOnly, GameDeviceManager.TouchPanel),
                "Input-only Dao registers inputs and leaves LED capability disabled");
            Check(HidDevice.CreatedCount == createdBefore + 1 && RegisteredDeviceCount() == 1,
                "Input-only Dao creates exactly one device");
            Check(inputOnly.Connection.Equals(IODetector.ButtonRingHidConnInfo), "Input-only Dao selects input connection settings");
            Check(SpinWait.SpinUntil(() => inputOnly.ReadCount > 0, 2000), "Input-only Dao reads reports");
            ResetDeviceFactory();
            Check(inputOnly.Transport.WriteCount == 0 && inputOnly.ConnectCount == 1,
                "Input-only Dao opens once without writing LEDs");

            input.ButtonRing.Enable = false;
            input.TouchPanel.Enable = false;
            createdBefore = HidDevice.CreatedCount;
            GameDeviceManager.Init();
            Check(GameDeviceManager.ButtonRing == null && GameDeviceManager.TouchPanel == null && GameDeviceManager.LedDevice == null,
                "Disabled Dao capabilities register no device");
            Check(HidDevice.CreatedCount == createdBefore && RegisteredDeviceCount() == 0,
                "All-disabled Dao creates no HID connection");
        }
        finally
        {
            ResetDeviceFactory();
            input.ButtonRing.Enable = previousButtonEnabled;
            input.TouchPanel.Enable = previousTouchEnabled;
            output.Led.Enable = previousLedEnabled;
            input.ButtonRing.PollingRateMs = previousButtonPolling;
            input.TouchPanel.PollingRateMs = previousTouchPolling;
            output.Led.RefreshRateMs = previousLedRefresh;
            IODetector.DeviceManufacturer = previousManufacturer;
            IODetector.ButtonRingHidConnInfo = previousButtonConnection;
            IODetector.LedDeviceHidConnInfo = previousLedConnection;
        }
    }

    static List<IGameDevice> RegisteredDevices() =>
        (List<IGameDevice>)typeof(GameDeviceManager).GetField("_devices", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    static int RegisteredDeviceCount()
    {
        var count = 0;
        foreach (var device in RegisteredDevices())
            if (device is IODevice) count++;
        return count;
    }

    static void ResetDeviceFactory()
    {
        var devices = RegisteredDevices();
        foreach (var device in devices)
            if (device is IODevice io) io.Dispose();
        devices.Clear();
        foreach (var name in new[] { "ButtonRing", "TouchPanel", "LedDevice" })
            typeof(GameDeviceManager).GetProperty(name, BindingFlags.Public | BindingFlags.Static)!.SetValue(null, null);
        typeof(GameDeviceManager).GetField("_initialized", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, false);
    }

    static void VerifyDaoLedPackets()
    {
        var colors = new Color[8];
        for (var i = 0; i < colors.Length; i++) colors[i] = new Color((i + 1) / 8f, .5f, .25f);
        Span<byte> packet = stackalloc byte[64];
        packet.Fill(255);
        DaoLedOutput.BuildUpdatePacket(packet, 7, colors, 128, .5f);
        Check(packet[0] == 7 && packet[25] == 64, "Dao report ID and cabinet brightness");
        for (var i = 0; i < 8; i++)
        {
            Check(packet[1 + i * 3] == (byte)((i + 1) / 8f * 127.5f), $"Dao LED {i + 1} red");
            Check(packet[2 + i * 3] == 63 && packet[3 + i * 3] == 31, $"Dao LED {i + 1} green/blue");
        }
        for (var i = 26; i < packet.Length; i++) Check(packet[i] == 0, $"Dao padding {i} cleared");
        var output = new DaoLedOutput();
        var stream = new HidSharp.HidStream();
        var device = new HidSharp.HidDevice();
        output.WriteLeds(colors, 128);
        output.WriteTo(stream, device);
        output.WriteTo(stream, device);
        Check(stream.Writes.Count == 1, "Dao unchanged output throttles after initial write");
        output.WriteLeds(colors, 129);
        output.WriteTo(stream, device);
        Check(stream.Writes.Count == 2 && stream.Writes[1][25] == 129, "Dao cabinet-only change is sent");
        output.Reset();
        output.WriteTo(stream, device);
        Check(stream.Writes.Count == 3, "Dao reconnect replays unchanged colors");
        Check(stream.Writes[0].Length == device.OutputReportLength, "Dao uses output report size");
    }

    static void VerifyNproProtocol()
    {
        // 6 字节小端触摸掩码：A1、C1、C2 与最后一个有效槽位 33 同时按下。
        var report = new byte[NproProtocol.InputReportLength];
        report[0] = 0b0000_0001;
        report[2] = 0b0000_0011;
        report[4] = 0b0000_0010;
        report[6] = 0b1000_0001;
        report[7] = 0b0000_1101;

        var buttons = new bool[NproProtocol.ButtonCount];
        var sensors = new bool[NproProtocol.SensorCount];
        NproProtocol.DecodeInputReport(report, buttons, sensors);
        Check(buttons[0] && buttons[7] && !buttons[1], "NPro ring buttons decode into zones 0-7");
        Check(buttons[9] && buttons[8] && buttons[11] && !buttons[10],
            "NPro extended buttons decode into Test/Select zones");
        Check(sensors[0] && sensors[16] && sensors[17] && sensors[33], "NPro touch mask decodes sensor slots");
        Check(!sensors[1] && !sensors[34], "NPro unset and reserved sensor slots stay released");
        CheckThrows<ArgumentException>(() => NproProtocol.DecodeInputReport(report.AsSpan(0, 7), buttons, sensors),
            "NPro rejects a short input report");

        report[7] = 0b0000_0010;
        NproProtocol.DecodeInputReport(report, buttons, sensors);
        Check(buttons[10] && !buttons[8] && !buttons[9] && !buttons[11], "NPro service button decodes alone");

        // GAME 管道的 bulk 是字节流：半包要缓存，粘包要拆开。
        var framer = new NproReportFramer();
        var frame = new byte[NproReportFramer.ReportLength];
        framer.Append(report.AsSpan(0, 3));
        Check(!framer.TryReadReport(frame), "NPro framer waits for a complete report");
        framer.Append(report.AsSpan(3));
        Check(framer.TryReadReport(frame), "NPro framer reassembles a split report");
        Check(frame[6] == report[6] && frame[7] == report[7], "NPro framer preserves the report payload");
        Check(!framer.TryReadReport(frame), "NPro framer consumes each report exactly once");
        framer.Append(report);
        framer.Append(report);
        Check(framer.TryReadReport(frame) && framer.TryReadReport(frame), "NPro framer splits reports delivered in one chunk");
        Check(!framer.TryReadReport(frame), "NPro framer stops at the last complete report");
        CheckThrows<ArgumentOutOfRangeException>(() => framer.Append(new byte[NproReportFramer.MaxChunkLength + 1]),
            "NPro framer rejects oversized chunks");
        framer.Append(report.AsSpan(0, 4));
        framer.Clear();
        Check(!framer.TryReadReport(frame), "NPro framer drops the partial report on disconnect");

        var led = new byte[NproProtocol.MaxLedFrameLength];
        var colorLength = NproProtocol.BuildLedColorFrame(led, 3, new Color(1f, .5f, 0f), .5f);
        Check(colorLength == 10, "NPro color frame has no byte to escape");
        Check(led[0] == 0xE0 && led[1] == 0x11 && led[2] == 0x01 && led[3] == 0x05 && led[4] == 0x31 && led[5] == 3,
            "NPro color frame header matches the SEGA light board command");
        Check(led[6] == 127 && led[7] == 63 && led[8] == 0, "NPro color frame applies brightness");
        byte checksum = 0;
        for (var i = 1; i < 9; i++) checksum += led[i];
        Check(led[9] == checksum, "NPro color frame checksum covers dst through payload");

        var updateLength = NproProtocol.BuildLedUpdateFrame(led);
        Check(updateLength == 6 && led[3] == 0x01 && led[4] == 0x3C && led[5] == 0x4F,
            "NPro refresh frame matches the light board update command");

        // 负载里出现同步字或转义符时必须转义，否则固件会把负载当成新的帧头。
        var escapedLength = NproProtocol.BuildLedFrame(led, 0x31, new byte[] { 0xE0, 0xD0, 0xE1, 0xD1 });
        Check(escapedLength == 12 && led[0] == 0xE0, "NPro escaping keeps the frame header raw");
        Check(led[5] == 0xD0 && led[6] == 0xDF && led[7] == 0xD0 && led[8] == 0xCF,
            "NPro escapes the sync word and the escape byte in the payload");
        Check(led[9] == 0xE1 && led[10] == 0xD1 && led[11] == 0xAA,
            "NPro leaves non-escaped payload bytes untouched and appends the checksum");
    }
}
