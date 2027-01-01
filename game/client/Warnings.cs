using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Game.Client;

/// <summary>Tells someone what is wrong with them, and leaves it to them what to do about it.</summary>
public static class Warnings
{
    public static string Of(ClientSession session) => session.Vitals is not { } me ? ""
        : me.Exposure < -35f && session.Weather.Feels < -Vitals.Pleasant ? "You are freezing"
        : me.Exposure > 35f && session.Weather.Feels > Vitals.Pleasant ? "You are too hot"
        : me.Water < 25f ? "You are thirsty"
        : me.Food < 25f ? "You are hungry" : "";
}