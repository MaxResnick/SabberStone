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
using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneBasicAI.Meta;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;

namespace SabberStoneBasicAI.Bots
{
	public static class FirebatNaxxGameFactory
	{
		public const string DruidName = "Firebat Combo Druid";
		public const string WarlockName = "Firebat Zoo Warlock";

		public static Game Create(long? seed)
		{
			ValidateDecks();
			return new Game(new GameConfig
			{
				StartPlayer = -1,
				Player1Name = DruidName,
				Player1HeroClass = CardClass.DRUID,
				Player1Deck = Decks.FirebatNaxxComboDruid,
				Player2Name = WarlockName,
				Player2HeroClass = CardClass.WARLOCK,
				Player2Deck = Decks.FirebatNaxxZooWarlock,
				FormatType = FormatType.FT_WILD,
				FillDecks = false,
				Shuffle = true,
				SkipMulligan = false,
				History = false,
				Logging = false,
				RandomSeed = seed
			});
		}

		public static void ValidateDecks()
		{
			ValidateDeck("Combo Druid", Decks.FirebatNaxxComboDruid);
			ValidateDeck("Zoo Warlock", Decks.FirebatNaxxZooWarlock);
		}

		private static void ValidateDeck(string name, IReadOnlyCollection<Card> deck)
		{
			if (deck.Count != 30)
				throw new InvalidOperationException($"{name} has {deck.Count} cards; expected 30.");
			if (deck.Any(card => card == null))
				throw new InvalidOperationException($"{name} contains an unknown card id.");
		}
	}
}
