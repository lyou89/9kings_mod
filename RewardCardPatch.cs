using GameplayInterface;
using HarmonyLib;

namespace NineKings
{
    internal static class RewardCardPatch
    {
        [HarmonyPatch(typeof(GameplayUI_HandCards), nameof(GameplayUI_HandCards.CreateRandomCardsFromKing))]
        private static class CreateRandomCards
        {
            private static void Prefix(ref int count)
            {
                int extra = NineKingsPlugin.ExtraCardsAfterWave.Value;
                if (extra == 0 || count <= 0)
                    return;

                count += extra;
            }
        }
    }
}
