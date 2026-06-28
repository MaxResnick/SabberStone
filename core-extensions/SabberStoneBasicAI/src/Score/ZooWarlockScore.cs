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
using SabberStoneCore.Model.Entities;

namespace SabberStoneBasicAI.Score
{
	public class ZooWarlockScore : Score
	{
		public override int Rate()
		{
			if (OpHeroHp < 1)
				return int.MaxValue;

			if (HeroHp < 1)
				return int.MinValue;

			int boardAttack = MinionTotAtk + HeroAtk;
			int opponentBoardAttack = OpMinionTotAtk + OpHeroAtk;
			int handBurn = CountInHand("Soulfire") * 4 + CountInHand("Power Overwhelming") * 4 + CountInHand("Doomguard") * 5;
			int lethalPressure = Math.Max(0, boardAttack + handBurn - OpHeroHp) * 1000;

			int result = 0;
			result += (30 - OpHeroHp) * 90;
			result += (HeroHp - 10) * 20;
			result += BoardZone.Count * 160;
			result -= OpBoardZone.Count * 75;
			result += (boardAttack - opponentBoardAttack) * 80;
			result += MinionTotHealth * 25;
			result -= OpMinionTotHealthTaunt * 350;
			result += HandCnt * 15;
			result += lethalPressure;

			return result;
		}

		public override Func<List<IPlayable>, List<int>> MulliganRule()
		{
			return cards => cards
				.Where(card => KeepInOpeningHand(card.Card.Name, card.Cost))
				.Select(card => card.Id)
				.ToList();
		}

		private static bool KeepInOpeningHand(string name, int cost)
		{
			switch (name)
			{
				case "Flame Imp":
				case "Voidwalker":
				case "Abusive Sergeant":
				case "Leper Gnome":
				case "Undertaker":
				case "Haunted Creeper":
				case "Knife Juggler":
				case "Nerubian Egg":
				case "Dire Wolf Alpha":
					return true;
				default:
					return cost <= 2 && name != "Soulfire" && name != "Power Overwhelming";
			}
		}

		private int CountInHand(string name)
		{
			return Hand.Count(card => card.Card.Name == name);
		}
	}
}
