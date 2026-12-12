using Terraria.ModLoader;

namespace AutoResearch
{
    public class ResearchKeybindsSystem : ModSystem
    {
        public static ModKeybind ResearchInventoryKey { get; private set; }
        public static ModKeybind ResearchRecipesKey { get; private set; }
        public static ModKeybind QuickCleanKey { get; private set; }

        public override void Load()
        {
            ResearchInventoryKey = KeybindLoader.RegisterKeybind(Mod, "Research Inventory", "K");
            ResearchRecipesKey = KeybindLoader.RegisterKeybind(Mod, "Research Craftable Recipes", "L");
            QuickCleanKey = KeybindLoader.RegisterKeybind(Mod, "Quick Clean Researched", "P");
        }

        public override void Unload()
        {
            ResearchInventoryKey = null;
            ResearchRecipesKey = null;
            QuickCleanKey = null;
        }
    }
}