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
	public class ComboDruidScore : Score
	{
		public override int Rate()
		{
			if (OpHeroHp < 1)
				return int.MaxValue;

			if (HeroHp < 1)
				return int.MinValue;

			int boardAttack = MinionTotAtk + HeroAtk;
			int opponentBoardAttack = OpMinionTotAtk + OpHeroAtk;
			int comboThreat = HasInHand("Force of Nature") && HasInHand("Savage Roar") ? 2500 : 0;
			int lethalPressure = Math.Max(0, 14 - OpHeroHp) * 250;

			int result = 0;
			result += (HeroHp - OpHeroHp) * 25;
			result += (MinionTotHealth - OpMinionTotHealth) * 20;
			result += (boardAttack - opponentBoardAttack) * 45;
			result += BoardZone.Count * 45;
			result -= OpBoardZone.Count * 60;
			result -= OpMinionTotAtk * 90;
			result -= OpMinionTotHealthTaunt * 250;
			result += Controller.BaseMana * 65;
			result += HandCnt * 30;
			result += comboThreat;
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
				case "Innervate":
				case "Wild Growth":
				case "Wrath":
				case "Shade of Naxxramas":
				case "Keeper of the Grove":
				case "Swipe":
					return true;
				default:
					return cost <= 2;
			}
		}

		private bool HasInHand(string name)
		{
			return Hand.Any(card => card.Card.Name == name);
		}
	}
}
