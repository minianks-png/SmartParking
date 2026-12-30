using System;

using SmartParking.Domain.Enums;

namespace SmartParking.Domain.DomainModels
{
    /// <summary>
    /// Bảng giá của một loại xe. Đây là nơi duy nhất chứa công thức tính phí;
    /// server lưu các giá trị trong bảng LinkedPricing nên đổi giá không phải build lại.
    /// </summary>
    public class PricingRule
    {
        public int ID { get; set; }

        public VehicleType VehicleType { get; set; }

        /// <summary>Phí khi gửi và lấy xe trong ngày.</summary>
        public decimal DayFee { get; set; }

        /// <summary>Phí cho mỗi đêm.</summary>
        public decimal OvernightFee { get; set; }

        /// <summary>
        /// Gửi ngắn hơn số giờ này thì tính phí ban ngày dù có qua 0 giờ.
        /// Ví dụ vào 23:55, ra 00:05 không bị tính một đêm.
        /// </summary>
        public int MinOvernightHours { get; set; }

        public bool IsActive { get; set; } = true;

        public static PricingRule Default(VehicleType type) => type switch
        {
            VehicleType.Motorcycle => new PricingRule { VehicleType = type, DayFee = 5000, OvernightFee = 10000, MinOvernightHours = 4 },
            VehicleType.Car => new PricingRule { VehicleType = type, DayFee = 30000, OvernightFee = 60000, MinOvernightHours = 4 },
            _ => throw new InvalidOperationException("Loại phương tiện không được hỗ trợ.")
        };

        public decimal CalculateFee(DateTime entryTime, DateTime exitTime)
        {
            if (exitTime < entryTime)
                throw new ArgumentException("Thời gian ra không thể nhỏ hơn thời gian vào.");

            // Số lần qua 0 giờ: 10/10 -> 12/10 là 2 đêm.
            int nights = (exitTime.Date - entryTime.Date).Days;
            bool shortStay = exitTime - entryTime < TimeSpan.FromHours(MinOvernightHours);
            return nights == 0 || shortStay ? DayFee : OvernightFee * nights;
        }
    }
}
