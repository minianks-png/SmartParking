using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using SmartParking.Client;

namespace SmartParking.DesktopApp
{
    /// <summary>Một ô đỗ trên sơ đồ bãi xe. Bấm chuột, Enter hoặc phím cách để xem chi tiết.</summary>
    public partial class SlotCard : UserControl
    {
        private static readonly Brush OccupiedBackground = Frozen(0xFE, 0xF6, 0xF6);
        private static readonly Brush OccupiedBorder = Frozen(0xF3, 0xC6, 0xC6);
        private static readonly Brush ActiveBorder = Frozen(0x4F, 0x46, 0xE5);
        private static readonly Brush HeldBackground = Frozen(0xFF, 0xFA, 0xEB);
        private static readonly Brush HeldBorder = Frozen(0xF5, 0xCE, 0x7A);
        private static readonly Brush HeldText = Frozen(0x92, 0x40, 0x0E);
        private readonly Brush _normalBorder;

        public event EventHandler? Selected;

        public SlotCard(SlotView slot)
        {
            InitializeComponent();

            SlotText.Text = SlotTextFree.Text = slot.Number;
            string state = "còn trống";

            if (slot.IsOccupied)
            {
                bool car = slot.IsCar;
                FreePanel.Visibility = Visibility.Collapsed;
                OccupiedPanel.Visibility = Visibility.Visible;
                CarView.Visibility = car ? Visibility.Visible : Visibility.Collapsed;
                BikeView.Visibility = car ? Visibility.Collapsed : Visibility.Visible;
                PlateText.Text = slot.Plate ?? "Không rõ";
                DurationText.Text = FormatDuration(slot.EntryTime ?? DateTime.Now);
                CardBorder.Background = OccupiedBackground;
                CardBorder.BorderBrush = OccupiedBorder;
                state = "đang gửi xe " + PlateText.Text;
            }
            else if (slot.IsHeld)
            {
                FreeStateText.Text = slot.State == "blocked" ? "Có vật cản" : $"Giữ cho {slot.Plate}\nđến {slot.Until:HH:mm}";
                FreeStateText.Foreground = HeldText;
                CardBorder.Background = HeldBackground;
                CardBorder.BorderBrush = HeldBorder;
                state = FreeStateText.Text.ToLowerInvariant();
            }

            _normalBorder = CardBorder.BorderBrush;
            AutomationProperties.SetName(this, $"Ô {slot.Number}, {state}");

            MouseEnter += (_, _) => CardBorder.BorderBrush = ActiveBorder;
            MouseLeave += (_, _) => { if (!IsKeyboardFocused) CardBorder.BorderBrush = _normalBorder; };
            GotKeyboardFocus += (_, _) => CardBorder.BorderBrush = ActiveBorder;
            LostKeyboardFocus += (_, _) => CardBorder.BorderBrush = _normalBorder;
            MouseLeftButtonUp += (_, _) => Selected?.Invoke(this, EventArgs.Empty);
            KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Space)) return;
                e.Handled = true;
                Selected?.Invoke(this, EventArgs.Empty);
            };
        }

        public static string FormatDuration(DateTime entryTime)
        {
            TimeSpan time = DateTime.Now - entryTime;
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            if (time.TotalDays >= 1) return $"{(int)time.TotalDays} ngày {time.Hours} giờ";
            return time.TotalHours >= 1 ? $"{time.Hours} giờ {time.Minutes} phút" : $"{time.Minutes} phút";
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
