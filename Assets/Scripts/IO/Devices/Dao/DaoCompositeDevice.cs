#if UNITY_STANDALONE
using System;
using System.Threading;
using HidSharp;
using MajdataPlay.Diagnostics;
using UnityEngine;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>A single Maimoller connection supplies buttons, touch and optionally LEDs.</summary>
    internal sealed class DaoCompositeDevice : HidDevice, IButtonRingDevice, ITouchPanelDevice, ILedDevice
    {
        readonly InputStateBuffer _buttons = new InputStateBuffer(12);
        readonly InputStateBuffer _touch = new InputStateBuffer(35);
        readonly bool[] _reportTouch = new bool[35];
        readonly DaoLedOutput _leds = new DaoLedOutput();
        readonly object _reportLock = new object();
        readonly bool _readInputs;
        readonly bool _writeLeds;

        /// <summary>The latest physical touch report, guarded by <see cref="_reportLock"/>.</summary>
        private ulong _touchReport;

        /// <summary>Touch presses captured even if a subsequent report releases them before sampling.</summary>
        private ulong _touchPresses;

        /// <summary>Whether the touch report has changed generation since the last frame.</summary>
        private bool _hasTouchReport;

        /// <summary>Whether the main thread must discard the previous connection's touch history.</summary>
        private bool _resetTouchHistory;

        private CancellationTokenSource? _ledCancellation;
        private Thread? _ledWriter;

        /// <summary>The cabinet touch history, updated once on the main thread.</summary>
        private DaoTouchFrame _gameplayTouch;

        /// <summary>Gets the logical touch levels and edges staged for this gameplay frame.</summary>
        internal DaoTouchFrame GameplayTouch => _gameplayTouch;

        public DaoCompositeDevice(bool writeLeds) : this(
            MajEnv.SystemSettings.IO.InputDevice.ButtonRing.Enable || MajEnv.SystemSettings.IO.InputDevice.TouchPanel.Enable,
            writeLeds)
        {
        }

        DaoCompositeDevice(bool readInputs, bool writeLeds)
            // Input and output share one physical HID connection. Preserve the LED connection
            // settings when this device is used exclusively for lighting.
            : base(readInputs ? IODetector.ButtonRingHidConnInfo : IODetector.LedDeviceHidConnInfo)
        {
            _readInputs = readInputs;
            _writeLeds = writeLeds;
        }

        protected override string DaemonThreadName => "IO/Dao Thread";
        protected override TimeSpan PollingInterval
        {
            get
            {
                var input = MajEnv.SystemSettings.IO.InputDevice;
                var interval = double.MaxValue;
                if (input.ButtonRing.Enable) interval = Math.Min(interval, input.ButtonRing.PollingRateMs);
                if (input.TouchPanel.Enable) interval = Math.Min(interval, input.TouchPanel.PollingRateMs);
                if (!_readInputs && _writeLeds) interval = MajEnv.SystemSettings.IO.OutputDevice.Led.RefreshRateMs;
                return TimeSpan.FromMilliseconds(interval == double.MaxValue ? 0 : Math.Max(0, interval));
            }
        }

        protected override void OnConnected(CancellationToken token)
        {
            base.OnConnected(token);
            _leds.Reset();
            if (!_readInputs || !_writeLeds)
            {
                return;
            }

            // Capture this connection so a reconnect cannot send old output through a new stream.
            var stream = Stream!;
            var device = Device!;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var writer = new Thread(() => WriteLedsUntilDisconnected(stream, device, cancellation.Token))
            {
                Name = "IO/Dao LED Thread",
                IsBackground = true,
            };
            try
            {
                writer.Start();
            }
            catch
            {
                cancellation.Dispose();
                throw;
            }
            _ledCancellation = cancellation;
            _ledWriter = writer;
        }

        protected override void Update(CancellationToken token)
        {
            if (_readInputs)
            {
                base.Update(token);
            }
            else if (_writeLeds)
            {
                _leds.WriteTo(Stream!, Device!);
            }
        }

        /// <summary>Writes lighting on a separate worker so a slow output report cannot block HID reads.</summary>
        private void WriteLedsUntilDisconnected(HidStream stream, HidSharp.HidDevice device, CancellationToken token)
        {
            var interval = TimeSpan.FromMilliseconds(Math.Max(1, MajEnv.SystemSettings.IO.OutputDevice.Led.RefreshRateMs));
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        _leds.WriteTo(stream, device);
                    }
                    catch (TimeoutException)
                    {
                        // Retry lighting on the next cycle while the input connection remains open.
                    }
                    if (token.WaitHandle.WaitOne(interval))
                    {
                        break;
                    }
                }
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested && ReferenceEquals(Stream, stream))
                {
                    MajDebug.LogWarning("IO", $"Dao lighting stopped for this connection: {error.Message}");
                }
            }
        }

        protected override void Parse(ReadOnlySpan<byte> report)
        {
            if (report.Length < 8) return;
            lock (_reportLock)
            {
                var data = report.Slice(1);
                Span<bool> states = stackalloc bool[12];
                for (var i = 0; i < 8; i++) states[i] = (data[5] & (1 << i)) != 0;
                states[8] = (data[6] & 4) != 0;
                states[9] = (data[6] & 8) != 0;
                states[10] = (data[6] & 1) != 0;
                states[11] = (data[6] & 2) != 0;
                KeyboardHelper.ReadFunctionButtons(states);

                for (var i = 0; i < 8; i++)
                {
                    _reportTouch[i] = (data[0] & (1 << i)) != 0;
                    _reportTouch[i + 8] = (data[1] & (1 << i)) != 0;
                    _reportTouch[i + 18] = (data[3] & (1 << i)) != 0;
                    _reportTouch[i + 26] = (data[4] & (1 << i)) != 0;
                }
                _reportTouch[16] = (data[2] & 1) != 0;
                _reportTouch[17] = (data[2] & 2) != 0;
                var touch = data[0] | ((ulong)data[1] << 8) | (((ulong)data[2] & 3) << 16) |
                    ((ulong)data[3] << 18) | ((ulong)data[4] << 26);
                _touchPresses |= touch & ~_touchReport;
                _touchReport = touch;
                _hasTouchReport = true;
                var ticks = InputClock.Now;
                _buttons.Publish(states, ticks);
                _touch.Publish(_reportTouch, ticks);
            }
        }

        protected override void OnDisconnected()
        {
            // IODevice disposes the HID stream before this callback, unblocking any pending write.
            _ledCancellation?.Cancel();
            _ledWriter?.Join();
            _ledCancellation?.Dispose();
            _ledWriter = null;
            _ledCancellation = null;
            lock (_reportLock)
            {
                _buttons.Clear();
                _touch.Clear();
                _touchReport = 0;
                _touchPresses = 0;
                _hasTouchReport = false;
                _resetTouchHistory = true;
            }
        }

        public override void OnPreUpdate()
        {
            lock (_reportLock)
            {
                _buttons.OnPreUpdate();
                _touch.OnPreUpdate();
                if (_resetTouchHistory)
                {
                    _gameplayTouch = default;
                    _resetTouchHistory = false;
                }
                _gameplayTouch.Advance(_touchReport, _touchPresses, _hasTouchReport);
                _touchPresses = 0;
                _hasTouchReport = false;
            }
        }

        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) => _buttons.CopyTo(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) => _buttons.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsButtonCurrentlyOn(int index) => _buttons.IsCurrentlyOn(index);
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) => _touch.CopyTo(states, hadOn, hadOff);
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) => _touch.CopyToEdgeTicks(pressTicks, releaseTicks);
        public bool IsSensorCurrentlyOn(int index) => _touch.IsCurrentlyOn(index);
        public void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness) => _leds.WriteLeds(colors, cabinetBrightness);
    }
}
#endif
