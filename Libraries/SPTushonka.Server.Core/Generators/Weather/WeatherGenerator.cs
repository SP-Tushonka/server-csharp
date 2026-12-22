using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Generators.Weather;

[Injectable]
public class WeatherGenerator(
    ISptLogger<WeatherGenerator> logger,
    TimeUtil timeUtil,
    WeatherHelper weatherHelper,
    WeatherConfig weatherConfig,
    WeightedRandomHelper weightedRandomHelper,
    RandomUtil randomUtil,
    IEnumerable<IWeatherPreset> weatherGenerators,
    ICloner cloner
)
{
    /// <summary>
    /// Generate a weather object to send to client
    /// </summary>
    /// <param name="currentSeason">What season is weather being generated for</param>
    /// <param name="presetWeights">Weather preset weights to pick from (values will be altered when generating more than 1)</param>
    /// <param name="timestamp">Optional - Current time in millisecond ticks</param>
    /// <param name="previousWeather">Optional - Weather of the period before, which can carry on into this one</param>
    /// <returns>A generated <see cref="Weather"/> object</returns>
    public Models.Eft.Weather.Weather GenerateWeather(
        Season currentSeason,
        ref Dictionary<WeatherPreset, double> presetWeights,
        long? timestamp = null,
        Models.Eft.Weather.Weather? previousWeather = null
    )
    {
        if (previousWeather is not null && randomUtil.GetChance100(weatherConfig.Weather.KeepWeatherChance))
        {
            return ContinueWeather(previousWeather, timestamp);
        }

        var previousPreset = previousWeather?.SptChosenPreset;
        if (presetWeights.Count == 0)
        {
            // No presets, get fresh cloned weights from config
            presetWeights = cloner.Clone(GetWeatherPresetWeightsBySeason(currentSeason));
        }

        // Only process when we have weights + there was previous preset chosen
        if (previousPreset.HasValue && presetWeights.ContainsKey(previousPreset.Value))
        {
            // We know last picked preset, Adjust weights
            // Make it less likely to be picked now
            // Clamp to 0
            presetWeights[previousPreset.Value] = Math.Max(0, presetWeights[previousPreset.Value] - 1);
        }

        // Assign value to previousPreset to be picked up next loop
        previousPreset = weightedRandomHelper.GetWeightedValue(presetWeights);

        // Check if chosen preset has been exhausted and reset if necessary
        if (presetWeights[previousPreset.Value] == 0)
        {
            // Flag for fresh presets
            presetWeights.Clear();
        }

        var result = GenerateWeatherByPreset(previousPreset.Value, timestamp);
        if (previousWeather is not null)
        {
            MoveClouds(result, previousWeather);
        }

        return result;
    }

    /// <summary>
    /// Gets weather property weights for the provided season
    /// </summary>
    /// <param name="currentSeason">Desired season to get weights for</param>
    /// <returns>A dictionary of weather preset weights</returns>
    public Dictionary<WeatherPreset, double> GetWeatherPresetWeightsBySeason(Season currentSeason)
    {
        return weatherConfig.Weather.WeatherPresetWeight.TryGetValue(currentSeason.ToString(), out var weights)
            ? weights
            : weatherConfig.Weather.WeatherPresetWeight.GetValueOrDefault("default")!;
    }

    /// <summary>
    /// Creates a <see cref="Weather"/> object that adheres to the chosen preset
    /// </summary>
    /// <param name="chosenPreset">The weather preset chosen to generate</param>
    /// <param name="timestamp">OPTIONAL - generate the weather object with a specific time instead of now</param>
    /// <returns>A generated <see cref="Weather"/> object</returns>
    protected SPTarkov.Server.Core.Models.Eft.Weather.Weather GenerateWeatherByPreset(WeatherPreset chosenPreset, long? timestamp)
    {
        var generator = weatherGenerators.FirstOrDefault(gen => gen.CanHandle(chosenPreset));
        if (generator is null)
        {
            logger.Warning($"Unable to find weather generator for: {chosenPreset}, falling back to sunny");

            generator = weatherGenerators.FirstOrDefault(gen => gen.CanHandle(WeatherPreset.SUNNY));
        }

        var presetWeights = GetWeatherWeightsByPreset(chosenPreset);
        var result = generator.Generate(presetWeights);

        // Set time values in result using now or passed in timestamp
        SetCurrentDateTime(result, timestamp);

        result.Temperature = GetRaidTemperature(result.Timestamp!.Value);

        // Needed to generate the weather that follows
        result.SptChosenPreset = chosenPreset;
        result.SptTargetCloud = result.Cloud;

        return result;
    }

    /// <summary>
    ///     Copy a weather object to a later time, the temperature keeps its distance from the average of the hour
    /// </summary>
    /// <param name="previousWeather">Weather to carry on</param>
    /// <param name="timestamp">OPTIONAL - time of the copy, now when not given</param>
    /// <returns>A <see cref="Weather"/> object for the later time</returns>
    protected Models.Eft.Weather.Weather ContinueWeather(Models.Eft.Weather.Weather previousWeather, long? timestamp)
    {
        var result = previousWeather with { };
        SetCurrentDateTime(result, timestamp);

        result.Temperature += GetAverageTemperature(result.Timestamp!.Value) - GetAverageTemperature(previousWeather.Timestamp!.Value);
        MoveClouds(result, previousWeather);

        return result;
    }

    /// <summary>
    ///     Move the clouds part of the way from the previous weather to the target of the new one
    /// </summary>
    /// <param name="weather">Weather to update</param>
    /// <param name="previousWeather">Weather of the period before</param>
    protected void MoveClouds(Models.Eft.Weather.Weather weather, Models.Eft.Weather.Weather previousWeather)
    {
        var cloud = double.Lerp(previousWeather.Cloud!.Value, weather.SptTargetCloud!.Value, weatherConfig.Weather.CloudChangeRate);

        weather.Cloud = Math.Round(cloud, 3);
    }

    /// <summary>
    /// Get the weather preset weights based on passed in preset, get defaults if preset not found in config
    /// </summary>
    /// <param name="weatherPreset">Desired preset</param>
    /// <returns>PresetWeights</returns>
    protected PresetWeights GetWeatherWeightsByPreset(WeatherPreset weatherPreset)
    {
        return weatherConfig.Weather.PresetWeights.TryGetValue(weatherPreset.ToString(), out var value)
            ? value
            : weatherConfig.Weather.PresetWeights["default"];
    }

    /// <summary>
    ///     Choose a temperature close to the average of the in-raid hour
    /// </summary>
    /// <param name="timestamp">Time to choose a temperature for</param>
    /// <returns>Temperature in degrees Celsius</returns>
    protected double GetRaidTemperature(long timestamp)
    {
        var variation = weatherConfig.Weather.Temperature.Variation;

        return GetAverageTemperature(timestamp) + randomUtil.GetInt(-variation, variation);
    }

    /// <summary>
    ///     Get the average temperature of the in-raid hour
    /// </summary>
    /// <param name="timestamp">Time to get the average for</param>
    /// <returns>Temperature in degrees Celsius</returns>
    protected double GetAverageTemperature(long timestamp)
    {
        return weatherConfig.Weather.Temperature.ByInRaidHour[weatherHelper.GetInRaidTime(timestamp).Hour];
    }

    /// <summary>
    ///     Set Weather date/time/timestamp values to now
    /// </summary>
    /// <param name="weather"> Object to update </param>
    /// <param name="timestamp"> Optional, timestamp used </param>
    protected void SetCurrentDateTime(Models.Eft.Weather.Weather weather, long? timestamp = null)
    {
        var inRaidTime = timestamp is null ? weatherHelper.GetInRaidTime() : weatherHelper.GetInRaidTime(timestamp.Value);
        var formattedDate = (timestamp.HasValue ? timeUtil.GetDateTimeFromTimeStamp(timestamp.Value) : DateTime.UtcNow).FormatToBsgDate();

        // The client compares this with its in-raid clock, so the date has to be the in-raid one as well
        var datetimeBsgFormat = $"{inRaidTime.FormatToBsgDate()} {inRaidTime.GetBsgFormattedWeatherTime()}";

        weather.Timestamp = timestamp ?? timeUtil.GetTimeStamp(); // matches weather.date
        weather.Date = formattedDate; // matches weather.timestamp
        weather.Time = datetimeBsgFormat;
        weather.SptInRaidTimestamp = weather.Timestamp;
    }
}
