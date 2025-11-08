using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace congestion.calculator
{
    public sealed class CongestionTaxCalculator
    {
        private readonly ITaxRuleRepository _taxRuleRepository;

        public CongestionTaxCalculator(ITaxRuleRepository taxRuleRepository)
        {
            _taxRuleRepository = taxRuleRepository ?? throw new ArgumentNullException(nameof(taxRuleRepository));
        }
        public async Task<int> GetTaxAsync(
            Vehicle vehicle,
            IEnumerable<DateTime> passages,
            string cityName,
            CancellationToken cancellationToken = default)
        {
            if (vehicle == null)
            {
                throw new ArgumentNullException(nameof(vehicle));
            }

            if (passages == null)
            {
                throw new ArgumentNullException(nameof(passages));
            }

            if (string.IsNullOrWhiteSpace(cityName))
            {
                throw new ArgumentException("City name must be provided.", nameof(cityName));
            }

            var passageList = passages
                .OrderBy(passage => passage)
                .ToList();

            if (passageList.Count == 0)
            {
                return 0;
            }

            var taxRule = await _taxRuleRepository
                .GetCityTaxRuleAsync(cityName, cancellationToken)
                .ConfigureAwait(false);

            if (taxRule.IsTollFreeVehicle(vehicle))
            {
                return 0;
            }

            var totalTax = 0;
            foreach (var dailyPassages in passageList.GroupBy(passage => passage.Date))
            {
                totalTax += CalculateDailyTax(vehicle, dailyPassages.ToList(), taxRule);
            }

            return totalTax;
        }


        public int GetTax(Vehicle vehicle, IEnumerable<DateTime> passages, string cityName)
        {
            return GetTaxAsync(vehicle, passages, cityName).GetAwaiter().GetResult();
        }

        public int GetTax(Vehicle vehicle, DateTime[] passages)
        {
            return GetTax(vehicle, passages ?? Array.Empty<DateTime>(), "Gothenburg");
        }

        private static int CalculateDailyTax(
            Vehicle vehicle,
            IReadOnlyList<DateTime> dailyPassages,
            CityTaxRule taxRule)
        {
            if (dailyPassages.Count == 0)
            {
                return 0;
            }

            var totalFee = 0;
            DateTime? intervalStart = null;
            var highestFeeInInterval = 0;

            foreach (var passage in dailyPassages)
            {
                if (taxRule.IsTollFreeDate(passage))
                {
                    continue;
                }

                var passageFee = taxRule.GetTollFee(passage.TimeOfDay);
                if (passageFee == 0)
                {
                    continue;
                }

                if (intervalStart == null)
                {
                    intervalStart = passage;
                    highestFeeInInterval = passageFee;
                    continue;
                }

                var minutesDifference = (int)(passage - intervalStart.Value).TotalMinutes;
                if (minutesDifference <= 60)
                {
                    if (passageFee > highestFeeInInterval)
                    {
                        highestFeeInInterval = passageFee;
                    }
                }
                else
                {
                    totalFee += highestFeeInInterval;
                    intervalStart = passage;
                    highestFeeInInterval = passageFee;
                }
            }

            if (intervalStart != null)
            {
                totalFee += highestFeeInInterval;
            }

            return Math.Min(totalFee, taxRule.MaxDailyTax);
        }
    }
}
