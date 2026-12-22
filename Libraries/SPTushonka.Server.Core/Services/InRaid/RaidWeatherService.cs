using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Generators.Weather;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Eft.Weather;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Services.Server;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Services.InRaid;

[Injectable(InjectionType.Singleton)]
public class RaidWeatherService(
    TimeUtil timeUtil,
    WeatherGenerator weatherGenerator,
    SeasonalEventService seasonalEventService,
    WeightedRandomHelper weightedRandomHelper,
    WeatherConfig weatherConfig,
    ICloner cloner
)
{
    protected readonly List<Weather> WeatherForecast = [];

    /// <summary>
    ///     Extend the weather data until it reaches the configured amount of hours into the future
    /// </summary>
    public void GenerateFutureWeatherAndCache(Season currentSeason)
    {
        // How far into future do we generate weather
        var currentTimestamp = timeUtil.GetTimeStamp();
        var futureTimestampToReach = currentTimestamp + timeUtil.GetHoursAsSeconds(weatherConfig.Weather.GenerateWeatherAmountHours ?? 1);

        // Store this so it can be passed into GenerateWeather()
        var previousWeather = WeatherForecast.LastOrDefault();

        // Keep adding new weather until we have reached desired future date
        var nextTimestamp = previousWeather is null ? currentTimestamp : previousWeather.Timestamp!.Value + GetWeightedWeatherTimePeriod();
        var presetWeights = cloner.Clone(weatherGenerator.GetWeatherPresetWeightsBySeason(currentSeason));
        while (nextTimestamp <= futureTimestampToReach)
        {
            // Pass by ref as method will alter weight values
            var newWeatherToAddToCache = weatherGenerator.GenerateWeather(currentSeason, ref presetWeights, nextTimestamp, previousWeather);

            // Add generated weather for time period to cache
            WeatherForecast.Add(newWeatherToAddToCache);

            // Store for use in next loop
            previousWeather = newWeatherToAddToCache;

            // Increment timestamp so next loop can begin at correct time
            nextTimestamp += GetWeightedWeatherTimePeriod();
        }
    }

    /// <summary>
    ///     Get a time period to increment by, e.g. 15 or 30 minutes as milliseconds
    /// </summary>
    /// <returns>milliseconds</returns>
    protected long GetWeightedWeatherTimePeriod()
    {
        var chosenTimePeriodMinutes = weightedRandomHelper
            .WeightedRandom(weatherConfig.Weather.TimePeriod.Values, weatherConfig.Weather.TimePeriod.Weights)
            .Item;

        return chosenTimePeriodMinutes * 60;
    }

    /// <summary>
    ///     Get the weather object that applies to the current time
    /// </summary>
    public Weather GetCurrentWeather()
    {
        var currentSeason = seasonalEventService.GetActiveWeatherSeason();
        ValidateWeatherDataExists(currentSeason);

        return WeatherForecast[0];
    }

    /// <summary>
    ///     Get all weather objects that apply to the current time + future
    /// </summary>
    public IEnumerable<Weather> GetUpcomingWeather()
    {
        var currentSeason = seasonalEventService.GetActiveWeatherSeason();
        ValidateWeatherDataExists(currentSeason);

        return WeatherForecast;
    }

    /// <summary>
    ///     Ensure future weather data exists
    /// </summary>
    protected void ValidateWeatherDataExists(Season currentSeason)
    {
        GenerateFutureWeatherAndCache(currentSeason);

        // Clear expired weather data, the last one that has started is the current weather
        var currentWeather = WeatherForecast.FindLast(weather => weather.Timestamp <= timeUtil.GetTimeStamp());
        WeatherForecast.RemoveAll(weather => weather.Timestamp < currentWeather?.Timestamp);
    }
}
