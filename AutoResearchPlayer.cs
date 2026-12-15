using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Creative;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;

namespace AutoResearch
{
    public class AutoResearchPlayer : ModPlayer
    {
        private const int LiquidScanRadius = 15;

        public override void PostUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;

            if (Player.difficulty != PlayerDifficultyID.Creative)
                return;

            if (!ModContent.GetInstance<AutoResearchConfig>().AutoResearch)
                return;

            AutoResearchInventory();
        }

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

        private void AutoResearchInventory()
        {
            Dictionary<int, int> unresearchedCounts = null;

            // Slots 0-49: main inventory, 50-53: coins, 54-57: ammo
            for (int i = 0; i < 58; i++)
                CountIfUnresearched(Player.inventory[i], ref unresearchedCounts);

            CountIfUnresearched(Main.mouseItem, ref unresearchedCounts);

            if (unresearchedCounts == null)
                return;

            List<int> newlyResearched = null;

            foreach (KeyValuePair<int, int> kvp in unresearchedCounts)
            {
                int? remaining = CreativeUI.GetSacrificesRemaining(kvp.Key);
                if (remaining.HasValue && remaining.Value > 0 && kvp.Value >= remaining.Value)
                {
                    CreativeUI.ResearchItem(kvp.Key);
                    newlyResearched ??= new List<int>();
                    newlyResearched.Add(kvp.Key);
                }
            }

            if (newlyResearched != null)
            {
                SoundEngine.PlaySound(SoundID.Grab);
                if (newlyResearched.Count == 1)
                    Main.NewText($"Auto-researched {Lang.GetItemNameValue(newlyResearched[0])}.", Color.LightGreen);
                else
                    Main.NewText($"Auto-researched {newlyResearched.Count} item(s).", Color.LightGreen);
            }
        }

        private static void CountIfUnresearched(Item item, ref Dictionary<int, int> counts)
        {
            if (item == null || item.IsAir)
                return;

            int? remaining = CreativeUI.GetSacrificesRemaining(item.type);
            if (!remaining.HasValue || remaining.Value <= 0)
                return;

            counts ??= new Dictionary<int, int>();
            counts.TryGetValue(item.type, out int current);
            counts[item.type] = current + item.stack;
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
            HashSet<int> alreadyShimmered = new();

            // 1. Gather all researched items and recursively crawl their station equivalencies
            for (int id = 1; id < ItemLoader.ItemCount; id++)
            {
                CreativeUI.GetSacrificeCount(id, out bool fullyResearched);
                if (fullyResearched)
                    AddItemAndStationsRecursive(Player, id, availableItems, availableTiles);
            }

            // Include unresearched items currently in your inventory
            for (int i = 0; i < 58; i++)
            {
                Item item = Player.inventory[i];
                if (!item.IsAir)
                    AddItemAndStationsRecursive(Player, item.type, availableItems, availableTiles);
            }

            // 2. Scan nearby tiles for Water, Lava, Honey, and Shimmer
            ScanNearbyLiquids(out bool nearWater, out bool nearLava, out bool nearHoney, out bool nearShimmer);

            bool[] oldAdjTiles = (bool[])Player.adjTile.Clone();
            bool oldAdjWater = Player.adjWater;
            bool oldAdjLava = Player.adjLava;
            bool oldAdjHoney = Player.adjHoney;
            bool oldAdjShimmer = Player.adjShimmer;

            int unlockedCount = 0;

            try
            {
                Player.adjWater |= nearWater;
                Player.adjLava |= nearLava;
                Player.adjHoney |= nearHoney;
                Player.adjShimmer |= nearShimmer;
                SyncPlayerAdjTiles(Player, availableTiles);

                bool unlockedAny;

                // 3. Recursively crawl crafting and Shimmer build trees
                do
                {
                    unlockedAny = false;

                    for (int i = 0; i < Recipe.numRecipes; i++)
                    {
                        Recipe recipe = Main.recipe[i];
                        if (recipe == null || recipe.Disabled || recipe.createItem.type <= ItemID.None)
                            continue;

                        int resultType = recipe.createItem.type;

                        int? remaining = CreativeUI.GetSacrificesRemaining(resultType);
                        if (!remaining.HasValue || remaining.Value <= 0)
                            continue;

                        if (!HasRequiredStations(recipe, availableTiles))
                            continue;

                        if (!HasRequiredConditions(recipe))
                            continue;

                        if (!HasRequiredIngredients(recipe, availableItems))
                            continue;

                        TryUnlockResearch(resultType, availableItems, availableTiles, ref unlockedCount, ref unlockedAny);
                    }

                    // Shimmer decrafts & direct transmutations (only when Shimmer is nearby)
                    if (nearShimmer)
                    {
                        List<int> itemsToCheck = availableItems.ToList();
                        foreach (int itemId in itemsToCheck)
                        {
                            if (!alreadyShimmered.Add(itemId))
                                continue;

                            if (ShimmerTransforms.IsItemTransformLocked(itemId))
                                continue;

                            int directTransform = ItemID.Sets.ShimmerTransformToItem[itemId];
                            if (directTransform > 0)
                                TryUnlockResearch(directTransform, availableItems, availableTiles, ref unlockedCount, ref unlockedAny);

                            int decraftIndex = ShimmerTransforms.GetDecraftingRecipeIndex(itemId);
                            if (decraftIndex >= 0 && decraftIndex < Recipe.numRecipes)
                            {
                                Recipe decraftRecipe = Main.recipe[decraftIndex];
                                if (decraftRecipe == null || !HasRequiredConditions(decraftRecipe))
                                    continue;

                                if (decraftRecipe.customShimmerResults != null && decraftRecipe.customShimmerResults.Count > 0)
                                {
                                    foreach (Item customResult in decraftRecipe.customShimmerResults)
                                    {
                                        if (!customResult.IsAir)
                                            TryUnlockResearch(customResult.type, availableItems, availableTiles, ref unlockedCount, ref unlockedAny);
                                    }
                                }
                                else
                                {
                                    foreach (Item ingredient in decraftRecipe.requiredItem)
                                    {
                                        if (!ingredient.IsAir)
                                            TryUnlockResearch(ingredient.type, availableItems, availableTiles, ref unlockedCount, ref unlockedAny);
                                    }
                                }
                            }
                        }
                    }
                }
                while (unlockedAny);

                // 4. Flag any unresearched stations that are blocking otherwise-craftable build trees
                HashSet<int> blockingTiles = FindBlockingStations(availableItems, availableTiles);

                SoundEngine.PlaySound(SoundID.Grab);
                string shimmerNote = nearShimmer ? " (Shimmer detected)" : "";
                Main.NewText($"Researched {unlockedCount} craftable/transmutable item(s){shimmerNote}.", Color.Cyan);

                if (blockingTiles.Count > 0)
                {
                    List<string> stationNames = DescribeTiles(blockingTiles, maxNames: 6);
                    Main.NewText($"Missing stations blocking further recipes: {string.Join(", ", stationNames)}", Color.Yellow);
                }
            }
            finally
            {
                Array.Copy(oldAdjTiles, Player.adjTile, oldAdjTiles.Length);
                Player.adjWater = oldAdjWater;
                Player.adjLava = oldAdjLava;
                Player.adjHoney = oldAdjHoney;
                Player.adjShimmer = oldAdjShimmer;
            }
        }

        private void TryUnlockResearch(int itemId, HashSet<int> availableItems, HashSet<int> availableTiles, ref int unlockedCount, ref bool unlockedAny)
        {
            int? remaining = CreativeUI.GetSacrificesRemaining(itemId);
            if (remaining.HasValue && remaining.Value > 0)
            {
                CreativeUI.ResearchItem(itemId);
                unlockedCount++;
                unlockedAny = true;
            }

            if (!availableItems.Contains(itemId))
            {
                AddItemAndStationsRecursive(Player, itemId, availableItems, availableTiles);
                SyncPlayerAdjTiles(Player, availableTiles);
                unlockedAny = true;
            }
        }

        private static void AddItemAndStationsRecursive(Player player, int itemId, HashSet<int> items, HashSet<int> tiles)
        {
            items.Add(itemId);

            if (!ContentSamples.ItemsByType.TryGetValue(itemId, out Item sample) || sample.createTile < 0)
                return;

            Queue<int> pendingTiles = new();
            if (tiles.Add(sample.createTile))
                pendingTiles.Enqueue(sample.createTile);

            if (pendingTiles.Count == 0)
                return;

            bool[] oldAdj = (bool[])player.adjTile.Clone();
            bool oldWater = player.adjWater;
            bool oldLava = player.adjLava;
            bool oldHoney = player.adjHoney;
            bool oldShimmer = player.adjShimmer;
            bool oldAlchemy = player.alchemyTable;

            try
            {
                while (pendingTiles.Count > 0)
                {
                    int currentTile = pendingTiles.Dequeue();

                    foreach (int baseTile in GetVanillaBaseStations(currentTile))
                    {
                        if (tiles.Add(baseTile))
                            pendingTiles.Enqueue(baseTile);
                    }

                    SyncPlayerAdjTiles(player, tiles);
                    TileLoader.AdjTiles(player, currentTile);

                    for (int t = 0; t < player.adjTile.Length; t++)
                    {
                        if (player.adjTile[t] && tiles.Add(t))
                            pendingTiles.Enqueue(t);
                    }
                }
            }
            finally
            {
                Array.Copy(oldAdj, player.adjTile, oldAdj.Length);
                player.adjWater = oldWater;
                player.adjLava = oldLava;
                player.adjHoney = oldHoney;
                player.adjShimmer = oldShimmer;
                player.alchemyTable = oldAlchemy;
            }
        }

        private static void SyncPlayerAdjTiles(Player player, HashSet<int> tiles)
        {
            Array.Clear(player.adjTile, 0, player.adjTile.Length);
            foreach (int tileId in tiles)
            {
                if (tileId >= 0 && tileId < player.adjTile.Length)
                    player.adjTile[tileId] = true;
            }
        }

        private static IEnumerable<int> GetVanillaBaseStations(int tileId)
        {
            switch (tileId)
            {
                case TileID.MythrilAnvil:
                    yield return TileID.Anvils;
                    break;
                case TileID.AdamantiteForge:
                    yield return TileID.Hellforge;
                    yield return TileID.Furnaces;
                    break;
                case TileID.Hellforge:
                    yield return TileID.Furnaces;
                    break;
                case TileID.AlchemyTable:
                    yield return TileID.Bottles;
                    yield return TileID.Tables;
                    break;
                case TileID.BewitchingTable:
                case TileID.Tables2:
                    yield return TileID.Tables;
                    break;
            }
        }

        private static HashSet<int> FindBlockingStations(HashSet<int> availableItems, HashSet<int> availableTiles)
        {
            HashSet<int> missingTiles = new();

            for (int i = 0; i < Recipe.numRecipes; i++)
            {
                Recipe recipe = Main.recipe[i];
                if (recipe == null || recipe.Disabled || recipe.createItem.type <= ItemID.None)
                    continue;

                int? remaining = CreativeUI.GetSacrificesRemaining(recipe.createItem.type);
                if (!remaining.HasValue || remaining.Value <= 0)
                    continue;

                if (HasRequiredStations(recipe, availableTiles))
                    continue;

                if (!HasRequiredConditions(recipe) || !HasRequiredIngredients(recipe, availableItems))
                    continue;

                foreach (int reqTile in recipe.requiredTile)
                {
                    if (!availableTiles.Contains(reqTile))
                        missingTiles.Add(reqTile);
                }
            }

            return missingTiles;
        }

        private static List<string> DescribeTiles(HashSet<int> tileIds, int maxNames)
        {
            Dictionary<int, string> tileToItemName = new();
            foreach (KeyValuePair<int, Item> kvp in ContentSamples.ItemsByType)
            {
                int tile = kvp.Value.createTile;
                if (tile >= 0 && tileIds.Contains(tile) && !tileToItemName.ContainsKey(tile))
                    tileToItemName[tile] = Lang.GetItemNameValue(kvp.Key);
            }

            List<string> names = new();
            foreach (int tileId in tileIds)
            {
                if (tileToItemName.TryGetValue(tileId, out string name) && !string.IsNullOrWhiteSpace(name))
                    names.Add(name);
                else
                    names.Add($"Tile #{tileId}");

                if (names.Count >= maxNames)
                {
                    if (tileIds.Count > maxNames)
                        names.Add($"+{tileIds.Count - maxNames} more");
                    break;
                }
            }

            return names;
        }

        private void ScanNearbyLiquids(out bool nearWater, out bool nearLava, out bool nearHoney, out bool nearShimmer)
        {
            nearWater = Player.adjWater;
            nearLava = Player.adjLava;
            nearHoney = Player.adjHoney;
            nearShimmer = Player.adjShimmer;

            int centerX = (int)(Player.Center.X / 16f);
            int centerY = (int)(Player.Center.Y / 16f);

            int minX = Math.Max(1, centerX - LiquidScanRadius);
            int maxX = Math.Min(Main.maxTilesX - 2, centerX + LiquidScanRadius);
            int minY = Math.Max(1, centerY - LiquidScanRadius);
            int maxY = Math.Min(Main.maxTilesY - 2, centerY + LiquidScanRadius);

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    Tile tile = Framing.GetTileSafely(x, y);
                    if (tile.LiquidAmount <= 0)
                        continue;

                    switch (tile.LiquidType)
                    {
                        case LiquidID.Water:
                            nearWater = true;
                            break;
                        case LiquidID.Lava:
                            nearLava = true;
                            break;
                        case LiquidID.Honey:
                            nearHoney = true;
                            break;
                        case LiquidID.Shimmer:
                            nearShimmer = true;
                            break;
                    }

                    if (nearWater && nearLava && nearHoney && nearShimmer)
                        return;
                }
            }
        }

        private void QuickCleanInventory()
        {
            int cleanedStacks = 0;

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

        private static bool HasRequiredStations(Recipe recipe, HashSet<int> availableTiles)
        {
            foreach (int reqTile in recipe.requiredTile)
            {
                if (!availableTiles.Contains(reqTile))
                    return false;
            }
            return true;
        }

        private static bool HasRequiredConditions(Recipe recipe)
        {
            foreach (Condition condition in recipe.Conditions)
            {
                if (!condition.IsMet())
                    return false;
            }
            return true;
        }

        private static bool HasRequiredIngredients(Recipe recipe, HashSet<int> availableItems)
        {
            foreach (Item reqItem in recipe.requiredItem)
            {
                if (reqItem.IsAir || availableItems.Contains(reqItem.type))
                    continue;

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