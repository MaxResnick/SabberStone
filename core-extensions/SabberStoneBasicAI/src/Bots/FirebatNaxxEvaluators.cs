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
using SabberStoneBasicAI.Score;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneBasicAI.Bots
{
	public sealed class ScoreEvaluatorAdapter : IEvaluator
	{
		private readonly IScore _score;

		public ScoreEvaluatorAdapter(string name, IScore score)
		{
			Name = name;
			_score = score;
		}

		public string Name { get; }

		public EvaluationResult Evaluate(Game game, int playerId)
		{
			_score.Controller = game.ControllerById(playerId);
			return new EvaluationResult(_score.Rate());
		}
	}

	public sealed class FirebatNaxxDruidEvaluator : IEvaluator
	{
		public string Name => "Firebat Naxx Combo Druid evaluator";

		public EvaluationResult Evaluate(Game game, int playerId)
		{
			Controller c = game.ControllerById(playerId);
			Controller op = c.Opponent;

			if (op.PlayState == PlayState.LOST || op.PlayState == PlayState.CONCEDED || op.Hero.Health < 1)
				return new EvaluationResult(int.MaxValue);
			if (c.PlayState == PlayState.LOST || c.PlayState == PlayState.CONCEDED || c.Hero.Health < 1)
				return new EvaluationResult(int.MinValue);

			int boardAttack = BoardAttack(c);
			int opponentAttack = BoardAttack(op);
			int chargeComboDamage = ComboDamageFromHand(c);
			int publicLethalReach = boardAttack + chargeComboDamage;
			int tauntWall = op.BoardZone.Where(m => m.HasTaunt).Sum(m => m.Health + m.AttackDamage);

			var features = new Dictionary<string, int>
			{
				["health"] = (c.Hero.Health - op.Hero.Health) * 30,
				["armor"] = (c.Hero.Armor - op.Hero.Armor) * 18,
				["mana"] = c.BaseMana * 80 + c.RemainingMana * 8,
				["board_attack"] = (boardAttack - opponentAttack) * 55,
				["board_health"] = (BoardHealth(c) - BoardHealth(op)) * 22,
				["enemy_board_pressure"] = -opponentAttack * 110 - op.BoardZone.Count * 70,
				["taunt_wall"] = -tauntWall * 190,
				["hand"] = c.HandZone.Count * 45,
				["draw"] = CountInHand(c, "Ancient of Lore") * 150 + CountInHand(c, "Azure Drake") * 80,
				["ramp"] = CountInHand(c, "Wild Growth") * (c.BaseMana < 7 ? 180 : 15),
				["combo_pieces"] = ComboPieceScore(c),
				["lethal_reach"] = Math.Max(0, publicLethalReach - EffectiveHeroHealth(op)) * 1800,
				["survival_floor"] = c.Hero.Health <= opponentAttack + 5 ? -2200 : 0
			};

			return new EvaluationResult(features.Values.Sum(), features);
		}

		private static int ComboDamageFromHand(Controller c)
		{
			int force = CountInHand(c, "Force of Nature");
			int roars = CountInHand(c, "Savage Roar");
			if (force == 0 || roars == 0)
				return 0;

			int damage = 6 + roars * 8;
			if (c.RemainingMana >= 9 && roars > 1)
				damage += 8;
			return damage;
		}

		private static int ComboPieceScore(Controller c)
		{
			int force = CountInHand(c, "Force of Nature");
			int roars = CountInHand(c, "Savage Roar");
			int innervates = CountInHand(c, "Innervate");
			int score = force * 650 + roars * 450 + innervates * 110;
			if (force > 0 && roars > 0)
				score += c.BaseMana >= 9 || (c.BaseMana >= 7 && innervates > 0) ? 1800 : 850;
			return score;
		}

		private static int BoardAttack(Controller c)
		{
			return c.BoardZone.Sum(m => Math.Max(0, m.AttackDamage)) + c.Hero.TotalAttackDamage;
		}

		private static int BoardHealth(Controller c)
		{
			return c.BoardZone.Sum(m => Math.Max(0, m.Health));
		}

		private static int EffectiveHeroHealth(Controller c)
		{
			return c.Hero.Health + c.Hero.Armor;
		}

		private static int CountInHand(Controller c, string name)
		{
			return c.HandZone.Count(card => card.Card.Name == name);
		}
	}

	public sealed class FirebatNaxxZooEvaluator : IEvaluator
	{
		public string Name => "Firebat Naxx Zoo Warlock evaluator";

		public EvaluationResult Evaluate(Game game, int playerId)
		{
			Controller c = game.ControllerById(playerId);
			Controller op = c.Opponent;

			if (op.PlayState == PlayState.LOST || op.PlayState == PlayState.CONCEDED || op.Hero.Health < 1)
				return new EvaluationResult(int.MaxValue);
			if (c.PlayState == PlayState.LOST || c.PlayState == PlayState.CONCEDED || c.Hero.Health < 1)
				return new EvaluationResult(int.MinValue);

			int boardAttack = BoardAttack(c);
			int opponentAttack = BoardAttack(op);
			int burnReach = BurnFromHand(c);
			int tauntWall = op.BoardZone.Where(m => m.HasTaunt).Sum(m => m.Health + m.AttackDamage);

			var features = new Dictionary<string, int>
			{
				["face_damage"] = (30 - EffectiveHeroHealth(op)) * 115,
				["self_health"] = (c.Hero.Health - 10) * 18,
				["board_count"] = c.BoardZone.Count * 185 - op.BoardZone.Count * 85,
				["board_attack"] = (boardAttack - opponentAttack) * 95,
				["sticky_board"] = StickyBoardScore(c),
				["undertaker"] = c.BoardZone.Where(m => m.Card.Name == "Undertaker").Sum(m => m.AttackDamage + m.Health) * 170,
				["taunt_wall"] = -tauntWall * 260,
				["hand"] = c.HandZone.Count * 18,
				["curve"] = CurvePressure(c),
				["lethal_reach"] = Math.Max(0, boardAttack + burnReach - EffectiveHeroHealth(op)) * 2200,
				["druid_sweep_risk"] = SweepRisk(c) * -70
			};

			return new EvaluationResult(features.Values.Sum(), features);
		}

		private static int BurnFromHand(Controller c)
		{
			return CountInHand(c, "Soulfire") * 4
			       + CountInHand(c, "Power Overwhelming") * 4
			       + CountInHand(c, "Doomguard") * 5
			       + CountInHand(c, "Abusive Sergeant") * 2
			       + CountInHand(c, "Dark Iron Dwarf") * 2;
		}

		private static int StickyBoardScore(Controller c)
		{
			int score = 0;
			foreach (Minion minion in c.BoardZone)
			{
				if (minion.Card.Name == "Haunted Creeper" || minion.Card.Name == "Nerubian Egg" || minion.Card.Name == "Harvest Golem")
					score += 170;
				score += Math.Max(0, minion.Health - 1) * 20;
			}
			return score;
		}

		private static int CurvePressure(Controller c)
		{
			if (c.RemainingMana < 1)
				return 0;

			return c.HandZone
				.Where(card => card.Cost <= c.RemainingMana)
				.Sum(card => Math.Max(0, 4 - card.Cost) * 35);
		}

		private static int SweepRisk(Controller c)
		{
			return c.BoardZone.Count(m => m.Health <= 1) * 2 + c.BoardZone.Count(m => m.Health <= 4);
		}

		private static int BoardAttack(Controller c)
		{
			return c.BoardZone.Sum(m => Math.Max(0, m.AttackDamage)) + c.Hero.TotalAttackDamage;
		}

		private static int EffectiveHeroHealth(Controller c)
		{
			return c.Hero.Health + c.Hero.Armor;
		}

		private static int CountInHand(Controller c, string name)
		{
			return c.HandZone.Count(card => card.Card.Name == name);
		}
	}
}
