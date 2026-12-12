using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Creative;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace AutoResearch
{
    public class AutoResearchPlayer : ModPlayer
    {
        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            if (Player.whoAmI != Main.myPlayer)
                return;

            bool pressedInv = ResearchKeybindsSystem.ResearchInventoryKey.JustPressed;
            bool pressedRecipes = ResearchKeybindsSystem.ResearchRecipesKey.JustPressed;
            bool pressedClean = ResearchKeybindsSystem.QuickCleanKey.JustPressed;

            if (!pressedInv && !pressedRecipes && !pressedClean)
                return;

            if (Player.difficulty != PlayerDifficultyID.Creative)
            {
                Main.NewText("Research keybinds only work on Journey Mode characters.", Color.OrangeRed);
                return;
            }

            if (pressedInv)
                ResearchInventory();

            if (pressedRecipes)
                ResearchAvailableRecipes();

            if (pressedClean)
                QuickCleanInventory();
        }

        private void ResearchInventory()
        {
            int unlockedCount = 0;

            // Slots 0-49: main inventory, 50-53: coins, 54-57: ammo
            for (int i = 0; i < 58; i++)
            {
                Item item = Player.inventory[i];
                if (item.IsAir)
                    continue;

                int? remaining = CreativeUI.GetSacrificesRemaining(item.type);
                if (remaining.HasValue && remaining.Value > 0)
                {
                    CreativeUI.ResearchItem(item.type);
                    unlockedCount++;
                }
            }

            SoundEngine.PlaySound(SoundID.Grab);
            Main.NewText($"Researched {unlockedCount} new item(s) from inventory.", Color.LightGreen);
        }

        private void ResearchAvailableRecipes()
        {
            HashSet<int> availableItems = new();
            HashSet<int> availableTiles = new();

            // 1. Collect all already-researched items and their crafting station tiles
            for (int id = 1; id < ItemLoader.ItemCount; id++)
            {
                CreativeUI.GetSacrificeCount(id, out bool fullyResearched);
                if (fullyResearched)
                    AddItemAndStations(Player, id, availableItems, availableTiles);
            }

            // Also include unresearched items currently held in your inventory
            for (int i = 0; i < 58; i++)
            {
                Item item = Player.inventory[i];
                if (!item.IsAir)
                    AddItemAndStations(Player, item.type, availableItems, availableTiles);
            }

            int unlockedCount = 0;
            bool unlockedAny;

            // 2. Repeat until no further downstream recipes can be crafted
            do
            {
                unlockedAny = false;

                for (int i = 0; i < Recipe.numRecipes; i++)
                {
                    Recipe recipe = Main.recipe[i];
                    if (recipe == null || recipe.Disabled || recipe.createItem.type <= ItemID.None)
                        continue;

                    int resultType = recipe.createItem.type;

                    // Skip if already researched or not researchable
                    int? remaining = CreativeUI.GetSacrificesRemaining(resultType);
                    if (!remaining.HasValue || remaining.Value <= 0)
                        continue;

                    if (!HasRequiredStations(recipe, availableTiles))
                        continue;

                    if (!HasRequiredIngredients(recipe, availableItems))
                        continue;

                    CreativeUI.ResearchItem(resultType);
                    AddItemAndStations(Player, resultType, availableItems, availableTiles);
                    unlockedCount++;
                    unlockedAny = true;
                }
            }
            while (unlockedAny);

            SoundEngine.PlaySound(SoundID.Grab);
            Main.NewText($"Researched {unlockedCount} craftable recipe result(s).", Color.Cyan);
        }

        private void QuickCleanInventory()
        {
            int cleanedStacks = 0;

            // Only clean main inventory (0-49) and skip favorited items
            for (int i = 0; i < 50; i++)
            {
                Item item = Player.inventory[i];
                if (item.IsAir || item.favorited)
                    continue;

                CreativeUI.GetSacrificeCount(item.type, out bool fullyResearched);
                if (fullyResearched)
                {
                    item.TurnToAir();
                    cleanedStacks++;
                }
            }

            SoundEngine.PlaySound(SoundID.Grab);
            Main.NewText($"Quick Clean removed {cleanedStacks} researched item stack(s).", Color.Gold);
        }

        private static void AddItemAndStations(Player player, int itemId, HashSet<int> items, HashSet<int> tiles)
        {
            items.Add(itemId);

            if (ContentSamples.ItemsByType.TryGetValue(itemId, out Item sample) && sample.createTile >= 0)
            {
                int tileId = sample.createTile;
                tiles.Add(tileId);
                AddVanillaUpgradedStations(tileId, tiles);

                // Include modded station equivalencies via player.adjTile
                bool[] oldAdj = (bool[])player.adjTile.Clone();
                Array.Clear(player.adjTile, 0, player.adjTile.Length);

                TileLoader.AdjTiles(player, tileId);
                for (int t = 0; t < player.adjTile.Length; t++)
                {
                    if (player.adjTile[t])
                        tiles.Add(t);
                }

                Array.Copy(oldAdj, player.adjTile, oldAdj.Length);
            }
        }

        private static void AddVanillaUpgradedStations(int tileId, HashSet<int> tiles)
        {
            switch (tileId)
            {
                case TileID.MythrilAnvil:
                    tiles.Add(TileID.Anvils);
                    break;
                case TileID.AdamantiteForge:
                    tiles.Add(TileID.Hellforge);
                    tiles.Add(TileID.Furnaces);
                    break;
                case TileID.Hellforge:
                    tiles.Add(TileID.Furnaces);
                    break;
                case TileID.AlchemyTable:
                    tiles.Add(TileID.Bottles);
                    tiles.Add(TileID.Tables);
                    break;
                case TileID.BewitchingTable:
                case TileID.Tables2:
                    tiles.Add(TileID.Tables);
                    break;
            }
        }

        private static bool HasRequiredStations(Recipe recipe, HashSet<int> availableTiles)
        {
            foreach (int reqTile in recipe.requiredTile)
            {
                if (!availableTiles.Contains(reqTile))
                    return false;
            }
            return true;
        }

        private static bool HasRequiredIngredients(Recipe recipe, HashSet<int> availableItems)
        {
            foreach (Item reqItem in recipe.requiredItem)
            {
                if (availableItems.Contains(reqItem.type))
                    continue;

                // Support RecipeGroups (e.g., "Any Wood", "Any Iron Bar")
                bool groupSatisfied = false;
                foreach (int groupId in recipe.acceptedGroups)
                {
                    if (RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup group) &&
                        group.ContainsItem(reqItem.type) &&
                        group.ValidItems.Any(availableItems.Contains))
                    {
                        groupSatisfied = true;
                        break;
                    }
                }

                if (!groupSatisfied)
                    return false;
            }

            return true;
        }
    }
}