using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace congestion.calculator
{

    public sealed class CityTaxRule
    {
        public CityTaxRule(
            string cityName,
            int maxDailyTax,
            IEnumerable<TollInterval> tollIntervals,
            IEnumerable<int> tollFreeMonths,
            IEnumerable<DateTime> tollFreeDates,
            IEnumerable<VehicleType> tollFreeVehicles,
            bool tollFreeWeekends,
            bool tollFreeDayBeforeHoliday)
        {
            if (string.IsNullOrWhiteSpace(cityName))
            {
                throw new ArgumentException("City name must be provided.", nameof(cityName));
            }

            if (maxDailyTax < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDailyTax), "Max daily tax must be non-negative.");
            }

            CityName = cityName;
            MaxDailyTax = maxDailyTax;
            TollFreeWeekends = tollFreeWeekends;
            TollFreeDayBeforeHoliday = tollFreeDayBeforeHoliday;
            TollIntervals = new ReadOnlyCollection<TollInterval>(
                (tollIntervals ?? throw new ArgumentNullException(nameof(tollIntervals)))
                    .OrderBy(interval => interval.Start)
                    .ThenBy(interval => interval.End)
                    .ToList());

            TollFreeMonths = new ReadOnlyCollection<int>(
                (tollFreeMonths ?? Enumerable.Empty<int>())
                    .Distinct()
                    .OrderBy(month => month)
                    .ToList());

            TollFreeDates = new ReadOnlyCollection<DateTime>(
                (tollFreeDates ?? Enumerable.Empty<DateTime>())
                    .Select(date => date.Date)
                    .Distinct()
                    .OrderBy(date => date)
                    .ToList());

            TollFreeVehicles = new ReadOnlyCollection<VehicleType>(
                (tollFreeVehicles ?? Enumerable.Empty<VehicleType>())
                    .Distinct()
                    .OrderBy(vehicle => vehicle)
                    .ToList());
        }

        public string CityName { get; }

        public int MaxDailyTax { get; }

        public IReadOnlyCollection<TollInterval> TollIntervals { get; }

        public IReadOnlyCollection<int> TollFreeMonths { get; }

        public IReadOnlyCollection<DateTime> TollFreeDates { get; }

        public IReadOnlyCollection<VehicleType> TollFreeVehicles { get; }

        public bool TollFreeWeekends { get; }

        public bool TollFreeDayBeforeHoliday { get; }

        public bool IsTollFreeVehicle(Vehicle vehicle)
        {
            if (vehicle == null)
            {
                return false;
            }

            return TollFreeVehicles.Contains(vehicle.GetVehicleType());
        }

        public bool IsTollFreeDate(DateTime date)
        {
            if (TollFreeWeekends && IsWeekend(date))
            {
                return true;
            }

            if (TollFreeMonths.Contains(date.Month))
            {
                return true;
            }

            if (TollFreeDates.Contains(date.Date))
            {
                return true;
            }

            if (TollFreeDayBeforeHoliday && TollFreeDates.Contains(date.AddDays(1).Date))
            {
                return true;
            }

            return false;
        }

        public int GetTollFee(TimeSpan timeOfDay)
        {
            foreach (var interval in TollIntervals)
            {
                if (interval.Contains(timeOfDay))
                {
                    return interval.Amount;
                }
            }

            return 0;
        }

        private static bool IsWeekend(DateTime date)
        {
            return date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday;
        }
    }

    public sealed class TollInterval
    {
        public TollInterval(TimeSpan start, TimeSpan end, int amount)
        {
            if (start < TimeSpan.Zero || start >= TimeSpan.FromDays(1))
            {
                throw new ArgumentOutOfRangeException(nameof(start), "Start time must be within a single day.");
            }

            if (end < TimeSpan.Zero || end >= TimeSpan.FromDays(1))
            {
                throw new ArgumentOutOfRangeException(nameof(end), "End time must be within a single day.");
            }

            if (end < start)
            {
                throw new ArgumentException("End time must be greater than or equal to start time.", nameof(end));
            }

            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be non-negative.");
            }

            Start = start;
            End = end;
            Amount = amount;
        }

        public TimeSpan Start { get; }

        public TimeSpan End { get; }

        public int Amount { get; }

        public bool Contains(TimeSpan timeOfDay)
        {
            return timeOfDay >= Start && timeOfDay <= End;
        }
    }
}

