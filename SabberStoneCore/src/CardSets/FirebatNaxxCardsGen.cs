#region copyright
// SabberStone, Hearthstone Simulator in C# .NET Core
// Copyright (C) 2017-2019 SabberStone Team, darkfriend77 & rnilva
//
// SabberStone is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as
// published by the Free Software Foundation, either version 3 of the
// License.
// SabberStone is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
#endregion
using System.Collections.Generic;
using SabberStoneCore.Auras;
using SabberStoneCore.Conditions;
using SabberStoneCore.Enchants;
using SabberStoneCore.Enums;
using SabberStoneCore.Tasks;
using SabberStoneCore.Tasks.SimpleTasks;
using SabberStoneCore.Triggers;
using SabberStoneCore.src.Loader;

namespace SabberStoneCore.CardSets
{
	/// <summary>
	/// Minimal historical powers for the Firebat 2014 championship card ids used by the BasicAI matchup.
	/// Tavern Brawl card definitions are intentionally not loaded globally in SabberStone.
	/// </summary>
	public static class FirebatNaxxCardsGen
	{
		public static void AddAll(IDictionary<string, CardDef> cards)
		{
			cards.Add("FB_Champs_EX1_165", new CardDef(new Power
			{
				PowerTask = new TransformTask("FB_Champs_OG_044a", EntityType.SOURCE)
			}));
			cards.Add("FB_Champs_EX1_165a", new CardDef(new Power
			{
				PowerTask = new TransformTask("FB_Champs_EX1_165t1", EntityType.SOURCE)
			}));
			cards.Add("FB_Champs_EX1_165b", new CardDef(new Power
			{
				PowerTask = new TransformTask("FB_Champs_EX1_165t2", EntityType.SOURCE)
			}));
			cards.Add("FB_Champs_EX1_166", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_IF_AVAILABLE, 0 } }, new Power
			{
			}));
			cards.Add("FB_Champs_EX1_166a", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_TO_PLAY, 0 } }, new Power
			{
				PowerTask = new DamageTask(2, EntityType.TARGET)
			}));
			cards.Add("FB_Champs_EX1_166b", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_TO_PLAY, 0 }, { PlayReq.REQ_MINION_TARGET, 0 } }, new Power
			{
				PowerTask = new SilenceTask(EntityType.TARGET)
			}));
			cards.Add("FB_Champs_EX1_tk9", new CardDef(new Power
			{
				Trigger = new Trigger(TriggerType.TURN_END)
				{
					EitherTurn = true,
					SingleTask = new DestroyTask(EntityType.SOURCE)
				}
			}));
			cards.Add("FB_Champs_EX1_169", new CardDef(new Power
			{
				PowerTask = new TempManaTask(2)
			}));
			cards.Add("FB_Champs_EX1_571", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_NUM_MINION_SLOTS, 1 } }, new Power
			{
				PowerTask = new SummonTask("FB_Champs_EX1_tk9", 3)
			}));
			cards.Add("FB_Champs_NEW1_008a", new CardDef(new Power
			{
				PowerTask = new DrawTask(2)
			}));
			cards.Add("FB_Champs_NEW1_008b", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_TO_PLAY, 0 } }, new Power
			{
				PowerTask = new HealTask(5, EntityType.TARGET)
			}));

			cards.Add("FB_Champs_CS2_188", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_IF_AVAILABLE, 0 }, { PlayReq.REQ_MINION_TARGET, 0 } }, new Power
			{
				PowerTask = new AddEnchantmentTask("CS2_188o", EntityType.TARGET)
			}));
			cards.Add("FB_Champs_EX1_005", new CardDef(new Dictionary<PlayReq, int> { { PlayReq.REQ_TARGET_IF_AVAILABLE, 0 }, { PlayReq.REQ_MINION_TARGET, 0 }, { PlayReq.REQ_TARGET_MIN_ATTACK, 7 } }, new Power
			{
				PowerTask = new DestroyTask(EntityType.TARGET)
			}));
			cards.Add("FB_Champs_EX1_029", new CardDef(new Power
			{
				DeathrattleTask = new DamageTask(2, EntityType.OP_HERO)
			}));
			cards.Add("FB_Champs_EX1_556", new CardDef(new Power
			{
				DeathrattleTask = new SummonTask("FB_Champs_skele21", SummonSide.DEATHRATTLE)
			}));
			cards.Add("FB_Champs_FP1_028e", new CardDef(new Power
			{
				Enchant = new OngoingEnchant(Effects.AttackHealth_N(1))
			}));
			cards.Add("FB_Champs_FP1_028", new CardDef(new Power
			{
				InfoCardId = "FB_Champs_FP1_028e",
				Trigger = new Trigger(TriggerType.SUMMON)
				{
					TriggerSource = TriggerSource.FRIENDLY,
					Condition = SelfCondition.IsDeathrattleMinion,
					SingleTask = new AddEnchantmentTask("FB_Champs_FP1_028e", EntityType.SOURCE)
				}
			}));
			cards.Add("FB_Champs_NEW1_019", new CardDef(new Power
			{
				Trigger = new Trigger(TriggerType.AFTER_SUMMON)
				{
					TriggerSource = TriggerSource.MINIONS_EXCEPT_SELF,
					SingleTask = ComplexTask.DamageRandomTargets(1, EntityType.ENEMIES, 1)
				}
			}));
		}
	}
}
