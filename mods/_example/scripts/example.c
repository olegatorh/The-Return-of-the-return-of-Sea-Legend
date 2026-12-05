// Example mod script. It is loaded after the original program: it may define new functions, hook events and replace original functions.

void ModExample_Init()
{
	Mod_Log(Mod_Config("_example", "greeting", "hello"));
}

// 1. A hook: an engine event calls the function (the same events the original scripts use, see docs/MODDING.md)
#event_handler("evntSea_Hello", "ModExample_OnEvent");
void ModExample_OnEvent()
{
	Mod_Log("an engine event arrived");
}

// 2. A replacement: a function with the name of an original one takes its place for the whole game, e.g.
// float Whr_GetWindSpeed() { return 12.0; }
