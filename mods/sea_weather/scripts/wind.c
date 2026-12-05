// Mod "Sea weather" (living wind part): replaces the original Whr_OnWindChange (PROGRAM\Weather\WhrWeather.c), which writes Weather.Wind.Angle / Speed every frame:
// the original wobble is kept, the mod adds the slow veering of the wind (Mod_WindAngle, radians) and the gusts (Mod_WindFactor, a multiplier).
// Both come from the engine module SailingWeather; without it they are 0 and 1, so the wind is the original one.
void Whr_OnWindChange()
{
	float fDeltaTime = MakeFloat(GetDeltaTime()) * 0.001;
	fWeatherDelta = fWeatherDelta + fDeltaTime;

	float fSpd = fWeatherSpeed + (fWeatherSpeed / 6.0) * 0.1 * (sin(fWeatherDelta) + sin(0.2 * fWeatherDelta) + sin(PI + 0.8 * fWeatherDelta) + cos(1.5 * fWeatherDelta));
	float fAng = fWeatherAngle + 0.02 * (sin(fWeatherDelta) + sin(0.2 * fWeatherDelta) + sin(PI + 0.8 * fWeatherDelta) + cos(1.5 * fWeatherDelta));

	Weather.Wind.Angle = fAng + Mod_WindAngle();
	Weather.Wind.Speed = fSpd * Mod_WindFactor();
}
