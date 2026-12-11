using System;
using System.Collections.Generic;
using Cards;
using Core;
using Core.Entities;
using Core.Itens;
using GameplayInterface;
using HarmonyLib;

namespace NineKings
{
    internal static class ShopCardPatch
    {
        private static int _creating;
        private static bool _expandedDraw;

        [HarmonyPatch(typeof(GameplayUI_ShopView), "CreateStoreCards")]
        private static class CreateStoreCards
        {
            private static void Prefix()
            {
                if (_creating == 0)
                    _expandedDraw = false;
                _creating++;
            }

            private static void Postfix(GameplayUI_ShopView __instance)
            {
                if (_creating > 0)
                    _creating--;
                if (_creating > 0 || __instance == null)
                    return;

                int extra = Extra();
                if (extra == 0)
                    return;

                int shown = Count(__instance);
                if (!_expandedDraw || (shown > 0 && shown <= 3))
                    AddCards(__instance, extra);

                shown = Count(__instance);
                NineKingsPlugin.LogSource.LogInfo(
                    "Shop GameplayInterface.GameplayUI_ShopView.CreateStoreCards offered " + shown + " cards.");
            }
        }

        [HarmonyPatch(typeof(DeckSo), nameof(DeckSo.GetRandomCardsWithoutRepetition))]
        private static class RandomCards
        {
            private static void Prefix(ref int ammount)
            {
                if (_creating <= 0 || _expandedDraw || ammount <= 0)
                    return;

                int extra = Extra();
                if (extra == 0)
                    return;

                ammount += extra;
                _expandedDraw = true;
            }
        }

        private static int Extra()
        {
            int extra = NineKingsPlugin.ExtraShopCards.Value;
            if (extra < 1)
                return 0;
            if (extra > 3)
                return 3;
            return extra;
        }

        private static int Count(GameplayUI_ShopView shop)
        {
            return shop.m_Cards?.Count ?? 0;
        }

        private static void AddCards(GameplayUI_ShopView shop, int count)
        {
            try
            {
                DeckSo deck = Wave.PlayerKing?.Scriptable?.KingDeck;
                if (deck == null || count <= 0)
                    return;

                var seen = new HashSet<long>();
                var shown = shop.m_Cards;
                if (shown != null)
                {
                    for (int i = 0; i < shown.Count; i++)
                    {
                        CardSo card = shown[i]?.Card;
                        if (card != null)
                            seen.Add(card.Pointer.ToInt64());
                    }
                }

                var buffer = new Il2CppSystem.Collections.Generic.List<CardSo>();
                for (int n = 0; n < count; n++)
                {
                    CardSo pick = null;
                    for (int attempt = 0; attempt < 4 && pick == null; attempt++)
                    {
                        buffer.Clear();
                        deck.GetRandomCardsWithoutRepetition(12, buffer, true, true, null);
                        for (int i = 0; i < buffer.Count; i++)
                        {
                            CardSo candidate = buffer[i];
                            if (candidate != null && seen.Add(candidate.Pointer.ToInt64()))
                            {
                                pick = candidate;
                                break;
                            }
                        }
                    }

                    if (pick == null)
                        break;
                    shop.Create(pick);
                }

                Fit(shop);
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource.LogWarning("Shop extra cards failed: " + ex.Message);
            }
        }

        private static void Fit(GameplayUI_ShopView shop)
        {
            if (shop.m_Holder == null)
                return;

            int count = Count(shop);
            if (count <= 3)
                return;

            float spacing = shop.m_DefaultCardSpacing;
            if (spacing <= 0f)
                spacing = shop.m_Holder.spacing;
            if (spacing <= 0f)
                return;

            shop.m_Holder.spacing = spacing * 3f / count;
        }
    }
}
