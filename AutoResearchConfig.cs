using System.Collections.Generic;
using System.ComponentModel;
using Terraria.GameContent.Creative;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace AutoResearch
{
    public class AutoResearchConfig : ModConfig
    {
        public override ConfigScope Mode => ConfigScope.ClientSide;

        [DefaultValue(false)]
        public bool OneItemResearch { get; set; }

        [DefaultValue(false)]
        public bool AutoResearch { get; set; }

        public override void OnChanged()
        {
            OneItemResearchSystem.ApplyConfig(this);
        }
    }

    public class OneItemResearchSystem : ModSystem
    {
        private static Dictionary<int, int> _originalSacrificeCounts;

        public override void PostAddRecipes()
        {
            _originalSacrificeCounts = new Dictionary<int, int>(
                CreativeItemSacrificesCatalog.Instance.SacrificeCountNeededByItemId
            );

            ApplyConfig(ModContent.GetInstance<AutoResearchConfig>());
        }

        public override void Unload()
        {
            _originalSacrificeCounts = null;
        }

        public static void ApplyConfig(AutoResearchConfig config)
        {
            if (_originalSacrificeCounts == null || config == null)
                return;

            Dictionary<int, int> catalog = CreativeItemSacrificesCatalog.Instance.SacrificeCountNeededByItemId;

            foreach (KeyValuePair<int, int> kvp in _originalSacrificeCounts)
            {
                if (kvp.Value > 0)
                    catalog[kvp.Key] = config.OneItemResearch ? 1 : kvp.Value;
            }
        }
    }
}