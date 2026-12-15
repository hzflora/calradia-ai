using System.Text;

namespace CalradiaAI.GameData.Tests;

internal sealed class SyntheticGameFixture : IDisposable
{
    public string RootDirectory { get; }
    public string OutputDirectory { get; }

    public SyntheticGameFixture(
        string nativeVersion = "v1.4.8",
        string compileChangeset = "119303")
    {
        var baseDir = Path.Combine(Path.GetTempPath(), $"CalradiaAI_GameData_Test_{Guid.NewGuid():N}");
        RootDirectory = Path.Combine(baseDir, "Game");
        OutputDirectory = Path.Combine(baseDir, "Output");
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(OutputDirectory);

        WriteFile("package_info.txt", $"Compile Changeset: {compileChangeset}\nConfiguration: Shipping_Client\n");
        CreateOfficialModules(nativeVersion);
        CreateCommunityModToBeIgnored();
    }

    public void WriteFile(string relativePath, string content)
    {
        var full = Path.Combine(RootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void CreateOfficialModules(string version)
    {
        // Native (includes MP-only files that must be excluded from SP extraction)
        WriteFile("Modules/Native/SubModule.xml", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Module>
              <Name value="Native" />
              <Id value="Native" />
              <Version value="{version}" />
              <ModuleType value="Official" />
              <Xmls>
                <XmlNode>
                  <XmlName id="MPCharacters" path="mpcharacters" />
                  <IncludedGameTypes><GameType value="MultiplayerGame" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="Items" path="mpitems" />
                  <IncludedGameTypes><GameType value="MultiplayerGame" /></IncludedGameTypes>
                </XmlNode>
              </Xmls>
            </Module>
            """);

        WriteFile("Modules/Native/ModuleData/mpcharacters.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <MPCharacters>
              <NPCCharacter id="mp_dummy_troop" default_group="Infantry" level="20" name="{=MPDUMMY1}MP Dummy" occupation="Soldier" culture="Culture.empire">
                <Equipments><EquipmentRoster /></Equipments>
              </NPCCharacter>
            </MPCharacters>
            """);

        WriteFile("Modules/Native/ModuleData/mpitems.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <Items>
              <Item id="mp_only_sword" name="{=MPSWORD1}MP Only Sword" Type="OneHandedWeapon" />
            </Items>
            """);

        // SandBoxCore
        WriteFile("Modules/SandBoxCore/SubModule.xml", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Module>
              <Name value="SandBox Core" />
              <Id value="SandBoxCore" />
              <Version value="{version}" />
              <ModuleType value="Official" />
              <ModuleCategory value="Singleplayer" />
              <Xmls>
                <XmlNode>
                  <XmlName id="Items" path="items" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="SPCultures" path="spcultures" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="EquipmentRosters" path="sandboxcore_equipment_sets" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="SkillSets" path="sandboxcore_skill_sets" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="NPCCharacters" path="spnpccharacters" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="NPCCharacters" path="obsolete_characters" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
              </Xmls>
            </Module>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/spcultures.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <SPCultures>
              <Culture id="empire" name="{=CUL_EMP}Empire" is_main_culture="true"
                       basic_troop="NPCCharacter.syn_recruit"
                       elite_basic_troop="NPCCharacter.syn_cataphract"
                       melee_militia_troop="NPCCharacter.syn_recruit"
                       ranged_militia_troop="NPCCharacter.syn_archer" />
              <Culture id="aserai" name="{=CUL_ASE}Aserai" is_main_culture="true" />
              <Culture id="steppe_bandits" name="{=CUL_STB}Steppe Bandits" is_bandit="true" />
            </SPCultures>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/items/weapons.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <Items>
              <CraftedItem id="syn_sword" name="{=IT_SWD}Short Sword" crafting_template="OneHandedSword" culture="Culture.empire">
                <Pieces>
                  <Piece id="blade_1" Type="Blade" scale_factor="100" />
                  <Piece id="hilt_1" Type="Handle" scale_factor="95" />
                </Pieces>
              </CraftedItem>
              <CraftedItem id="syn_twohand_axe" name="{=IT_2HA}Battle Axe" crafting_template="TwoHandedAxe" culture="Culture.empire">
                <Pieces><Piece id="axe_head_1" Type="Blade" scale_factor="100" /></Pieces>
              </CraftedItem>
              <CraftedItem id="syn_lance" name="{=IT_LNC}Heavy Lance" crafting_template="TwoHandedPolearm" culture="Culture.empire">
                <Pieces><Piece id="lance_head_1" Type="Blade" scale_factor="100" /></Pieces>
              </CraftedItem>
              <CraftedItem id="syn_javelin" name="{=IT_JAV}Pilum" crafting_template="Javelin" culture="Culture.empire">
                <Pieces><Piece id="jav_head_1" Type="Blade" scale_factor="100" /></Pieces>
              </CraftedItem>
              <Item id="syn_bow" name="{=IT_BOW}Steppe Bow" Type="Bow" weight="1.1">
                <ItemComponent><Weapon weapon_class="Bow" /></ItemComponent>
              </Item>
              <Item id="syn_crossbow" name="{=IT_XBW}Heavy Crossbow" Type="Crossbow" weight="3.4">
                <ItemComponent><Weapon weapon_class="Crossbow" /></ItemComponent>
              </Item>
              <Item id="syn_shield" name="{=IT_SHD}Kite Shield" Type="Shield" weight="4.2">
                <ItemComponent><Weapon weapon_class="LargeShield" body_armor="10" /></ItemComponent>
              </Item>
            </Items>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/items/horses_and_others.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <Items>
              <Item id="syn_warhorse" name="{=IT_HRS}Imperial Charger{@Plural}imperial chargers{\@}" subtype="horse" item_category="war_horse" Type="Horse" weight="420">
                <ItemComponent><Horse monster="Monster.horse" speed="55" /></ItemComponent>
              </Item>
              <Item id="syn_camel" name="{=IT_CML}War Camel{@Plural}war camels{\@}" subtype="horse" item_category="war_horse" Type="Horse" weight="460">
                <ItemComponent><Horse monster="Monster.camel" speed="50" /></ItemComponent>
              </Item>
              <Item id="syn_harness" name="{=IT_HRN}Scale Barding" Type="HorseHarness" weight="45">
                <ItemComponent><Armor body_armor="42" /></ItemComponent>
              </Item>
              <Item id="syn_civilian_tunic" name="{=IT_TUN}Civilian Tunic" Type="BodyArmor" weight="1.2">
                <ItemComponent><Armor body_armor="4" leg_armor="2" arm_armor="1" /></ItemComponent>
              </Item>
            </Items>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/sandboxcore_equipment_sets.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <EquipmentRosters>
              <EquipmentRoster id="syn_civ_template" culture="Culture.empire">
                <EquipmentSet equipmentType="Civilian">
                  <Equipment slot="Body" id="Item.syn_civilian_tunic" />
                </EquipmentSet>
              </EquipmentRoster>
              <EquipmentRoster id="syn_stealth_template" culture="Culture.empire">
                <EquipmentSet equipmentType="Stealth">
                  <Equipment slot="Item0" id="Item.syn_bow" />
                </EquipmentSet>
              </EquipmentRoster>
            </EquipmentRosters>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/sandboxcore_skill_sets.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <SkillSets>
              <SkillSet id="syn_base_skills">
                <skill id="Athletics" value="40" />
                <skill id="OneHanded" value="50" />
                <skill id="Riding" value="25" />
              </SkillSet>
              <SkillSet id="syn_overridden_skills">
                <skill id="Athletics" value="10" />
              </SkillSet>
            </SkillSets>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/spnpccharacters.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <!-- Branching recruit with 3 upgrade targets, explicit 0 Riding, missing Crossbow -->
              <NPCCharacter id="syn_recruit" default_group="Infantry" level="6" name="{=TR_REC}Synthetic Recruit" occupation="Soldier" is_basic_troop="true" culture="Culture.empire" skill_template="SkillSet.syn_base_skills">
                <skills>
                  <skill id="OneHanded" value="65" />
                  <skill id="Riding" value="0" />
                </skills>
                <upgrade_targets>
                  <upgrade_target id="NPCCharacter.syn_shock_infantry" />
                  <upgrade_target id="NPCCharacter.syn_archer" />
                  <upgrade_target id="NPCCharacter.syn_crossbowman" />
                </upgrade_targets>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_sword" />
                    <equipment slot="Item1" id="Item.syn_shield" />
                    <equipment slot="Item2" id="Item.syn_javelin" />
                  </EquipmentRoster>
                  <EquipmentSet id="syn_civ_template" equipmentType="Civilian" />
                  <EquipmentSet id="syn_stealth_template" equipmentType="Stealth" />
                </Equipments>
              </NPCCharacter>

              <!-- Two-handed shock infantry -->
              <NPCCharacter id="syn_shock_infantry" default_group="infantry" level="26" name="{=TR_SHK}Shock Infantry" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="TwoHanded" value="160" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_twohand_axe" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Foot archer -->
              <NPCCharacter id="syn_archer" default_group="Ranged" level="16" name="{=TR_ARC}Imperial Archer" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="Bow" value="120" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_bow" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Foot crossbowman -->
              <NPCCharacter id="syn_crossbowman" default_group="Ranged" level="21" name="{=TR_XBW}Imperial Crossbowman" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="Crossbow" value="135" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_crossbow" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Shared direct Horse + HorseHarness outside EquipmentRoster (54-troop pattern) -->
              <NPCCharacter id="syn_cataphract" default_group="Cavalry" level="31" name="{=TR_CAT}Elite Cataphract" upgrade_requires="ItemCategory.war_horse" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="Polearm" value="260" /><skill id="Riding" value="200" /></skills>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_lance" />
                    <equipment slot="Item1" id="Item.syn_shield" />
                  </EquipmentRoster>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_lance" />
                    <equipment slot="Item1" id="Item.syn_sword" />
                  </EquipmentRoster>
                  <EquipmentSet id="syn_civ_template" equipmentType="Civilian" />
                  <equipment slot="Horse" id="Item.syn_warhorse" />
                  <equipment slot="HorseHarness" id="Item.syn_harness" />
                </Equipments>
              </NPCCharacter>

              <!-- Horse archer with shared horse -->
              <NPCCharacter id="syn_horse_archer" default_group="HorseArcher" level="26" name="{=TR_HAR}Khan Guard" upgrade_requires="ItemCategory.war_horse" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="Bow" value="200" /><skill id="Riding" value="200" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_bow" /></EquipmentRoster>
                  <equipment slot="Horse" id="Item.syn_warhorse" />
                </Equipments>
              </NPCCharacter>

              <!-- Mounted crossbowman + legacy civilian="true" roster (caravan_guard_empire / sword_sisters_sister_t5 pattern) -->
              <NPCCharacter id="syn_mounted_crossbow" default_group="HorseArcher" level="21" name="{=TR_MXB}Mounted Crossbow Guard" upgrade_requires="ItemCategory.horse" occupation="CaravanGuard" is_female="true" culture="Culture.empire">
                <skills><skill id="Crossbow" value="115" /><skill id="Riding" value="95" /></skills>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_crossbow" />
                    <equipment slot="Item1" id="Item.syn_sword" />
                  </EquipmentRoster>
                  <EquipmentRoster civilian="true">
                    <equipment slot="Item0" id="Item.syn_sword" />
                    <equipment slot="Item1" id="Item.syn_shield" />
                  </EquipmentRoster>
                  <equipment slot="Horse" id="Item.syn_warhorse" />
                </Equipments>
              </NPCCharacter>

              <!-- Camel cavalry -->
              <NPCCharacter id="syn_camel_rider" default_group="Cavalry" level="26" name="{=TR_CML}Jawwal Camel Rider" occupation="Soldier" culture="Culture.aserai">
                <skills><skill id="Riding" value="150" /><skill id="Polearm" value="140" /></skills>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_lance" />
                    <equipment slot="Horse" id="Item.syn_camel" />
                  </EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Conflicting mixed battle rosters -> must become TroopRole.Unknown with warning -->
              <NPCCharacter id="syn_mixed_unit" default_group="Ranged" level="16" name="{=TR_MIX}Mixed Skirmisher" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="Bow" value="60" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_bow" /></EquipmentRoster>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Hero (no level -> DerivedBaseTier=0, TroopKind=Hero, TroopRole=Special) -->
              <NPCCharacter id="syn_hero_lord" default_group="Cavalry" is_hero="true" name="{=TR_HR1}Lord Derthert" occupation="Lord" culture="Culture.empire">
                <skills><skill id="Leadership" value="180" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Non-combat tournament template with no occupation and {=!} name -->
              <NPCCharacter id="syn_tournament_tpl" default_group="Infantry" level="6" name="{=!}tournament_internal_set" culture="Culture.empire">
                <skills><skill id="OneHanded" value="20" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>

              <!-- Explicit character template -->
              <NPCCharacter id="syn_char_template" default_group="Infantry" is_template="true" name="{=!}template_fighter" occupation="Soldier" culture="Culture.empire">
                <skills><skill id="OneHanded" value="40" /></skills>
                <Equipments>
                  <EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster>
                </Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/obsolete_characters.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <NPCCharacter id="syn_obsolete_unit" default_group="Infantry" level="11" name="{=TR_OBS_MISSING}Old Unit" occupation="Soldier" is_obsolete="true" culture="Culture.empire">
                <skills><skill id="OneHanded" value="30" /></skills>
                <Equipments><EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster></Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/Languages/TR/language_data.xml", """
            <?xml version="1.0" encoding="utf-16"?>
            <LanguageData id="Türkçe">
              <LanguageFile xml_path="TR/std_spnpccharacters_xml_tur.xml" />
            </LanguageData>
            """);

        WriteFile("Modules/SandBoxCore/ModuleData/Languages/TR/std_spnpccharacters_xml_tur.xml", """
            <?xml version="1.0" encoding="utf-16"?>
            <base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" type="string">
              <tags><tag language="Türkçe" /></tags>
              <strings>
                <string id="TR_REC" text="Sentetik Acemi{@Plural}sentetik acemiler{\@}" />
                <string id="TR_SHK" text="Şok Piyadesi" />
                <string id="TR_ARC" text="İmparatorluk Okçusu" />
                <string id="TR_XBW" text="İmparatorluk Arbaletçisi" />
                <string id="TR_CAT" text="Elit Katafrakt" />
                <string id="TR_HAR" text="Han Muhafızı" />
                <string id="TR_MXB" text="Atlı Arbaletçi Muhafız" />
                <string id="TR_CML" text="Cevval Deve Süvarisi" />
                <string id="TR_MIX" text="Karma Avcı" />
                <string id="TR_HR1" text="Lord Derthert" />
              </strings>
            </base>
            """);

        // SandBox (cross-module upgrade to SandBoxCore + SkillSet override)
        WriteFile("Modules/SandBox/SubModule.xml", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Module>
              <Name value="Sandbox" />
              <Id value="Sandbox" />
              <Version value="{version}" />
              <ModuleType value="Official" />
              <ModuleCategory value="Singleplayer" />
              <Xmls>
                <XmlNode>
                  <XmlName id="SkillSets" path="sandbox_skill_sets" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
                <XmlNode>
                  <XmlName id="NPCCharacters" path="bandits" />
                  <IncludedGameTypes><GameType value="Campaign" /><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
              </Xmls>
            </Module>
            """);

        WriteFile("Modules/SandBox/ModuleData/sandbox_skill_sets.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <SkillSets>
              <SkillSet id="syn_overridden_skills">
                <skill id="Athletics" value="85" />
                <skill id="Riding" value="75" />
              </SkillSet>
            </SkillSets>
            """);

        WriteFile("Modules/SandBox/ModuleData/bandits.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <NPCCharacter id="syn_steppe_bandit" default_group="HorseArcher" level="16" name="{=TR_BND}Steppe Raider" occupation="Bandit" culture="Culture.steppe_bandits" skill_template="SkillSet.syn_overridden_skills">
                <upgrade_targets>
                  <upgrade_target id="NPCCharacter.syn_horse_archer" />
                </upgrade_targets>
                <Equipments>
                  <EquipmentRoster>
                    <equipment slot="Item0" id="Item.syn_bow" />
                    <equipment slot="Horse" id="Item.syn_warhorse" />
                  </EquipmentRoster>
                </Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);

        WriteFile("Modules/SandBox/ModuleData/Languages/TR/language_data.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <LanguageData id="Türkçe">
              <LanguageFile xml_path="TR/std_bandits_xml_tur.xml" />
            </LanguageData>
            """);

        WriteFile("Modules/SandBox/ModuleData/Languages/TR/std_bandits_xml_tur.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <base type="string">
              <strings>
                <string id="TR_BND" text="Bozkır Akıncısı" />
              </strings>
            </base>
            """);

        // StoryMode
        WriteFile("Modules/StoryMode/SubModule.xml", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Module>
              <Name value="StoryMode" />
              <Id value="StoryMode" />
              <Version value="{version}" />
              <ModuleType value="Official" />
              <ModuleCategory value="Singleplayer" />
              <Xmls>
                <XmlNode>
                  <XmlName id="NPCCharacters" path="story_mode_characters" />
                  <IncludedGameTypes><GameType value="CampaignStoryMode" /></IncludedGameTypes>
                </XmlNode>
              </Xmls>
            </Module>
            """);

        WriteFile("Modules/StoryMode/ModuleData/story_mode_characters.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <NPCCharacter id="syn_story_hero" default_group="Infantry" is_hero="true" name="{=TR_STH}Story Brother" occupation="Lord" culture="Culture.empire">
                <Equipments><EquipmentRoster><equipment slot="Item0" id="Item.syn_sword" /></EquipmentRoster></Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);

        WriteFile("Modules/StoryMode/ModuleData/Languages/TR/language_data.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <LanguageData id="Türkçe">
              <LanguageFile xml_path="TR/std_story_mode_characters_xml_tur.xml" />
            </LanguageData>
            """);

        WriteFile("Modules/StoryMode/ModuleData/Languages/TR/std_story_mode_characters_xml_tur.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <base type="string">
              <strings>
                <string id="TR_STH" text="Hikâye Kardeşi" />
              </strings>
            </base>
            """);
    }

    private void CreateCommunityModToBeIgnored()
    {
        WriteFile("Modules/CommunityOverhaul/SubModule.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <Module>
              <Name value="Community Overhaul" />
              <Id value="CommunityOverhaul" />
              <Version value="v1.0.0" />
              <ModuleType value="Community" />
              <Xmls>
                <XmlNode>
                  <XmlName id="NPCCharacters" path="mod_troops" />
                  <IncludedGameTypes><GameType value="Campaign" /></IncludedGameTypes>
                </XmlNode>
              </Xmls>
            </Module>
            """);

        WriteFile("Modules/CommunityOverhaul/ModuleData/mod_troops.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <NPCCharacters>
              <NPCCharacter id="mod_super_troop" default_group="Infantry" level="31" name="{=MOD1}Modded Troop" occupation="Soldier" culture="Culture.empire">
                <Equipments><EquipmentRoster /></Equipments>
              </NPCCharacter>
            </NPCCharacters>
            """);
    }

    public void Dispose()
    {
        try
        {
            var parent = Directory.GetParent(RootDirectory)?.FullName;
            if (parent is not null && Directory.Exists(parent))
            {
                Directory.Delete(parent, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup races
        }
    }
}
