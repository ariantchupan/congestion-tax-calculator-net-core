using System.Threading;
using System.Threading.Tasks;

namespace congestion.calculator
{
   
    public interface ITaxRuleRepository
    {
        Task<CityTaxRule> GetCityTaxRuleAsync(string cityName, CancellationToken cancellationToken = default);
    }
}

