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
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public enum FirebatNaxxSide
	{
		ComboDruid,
		ZooWarlock
	}

	public interface IPolicyValueNet
	{
		string Name { get; }
		PolicyValuePrediction Predict(Game game, int playerId, IReadOnlyList<PlayerTask> legalActions);
	}

	public interface IHiddenStatePredictor
	{
		string Name { get; }
		HiddenStateBelief Predict(Game game, int playerId);
	}

	public sealed class PolicyValuePrediction
	{
		public PolicyValuePrediction(double value, IDictionary<string, double> actionPriors, IDictionary<string, double> features)
		{
			Value = Math.Max(-1.0, Math.Min(1.0, value));
			ActionPriors = actionPriors == null
				? new Dictionary<string, double>()
				: new Dictionary<string, double>(actionPriors);
			Features = features == null
				? new Dictionary<string, double>()
				: new Dictionary<string, double>(features);
		}

		public double Value { get; }
		public IReadOnlyDictionary<string, double> ActionPriors { get; }
		public IReadOnlyDictionary<string, double> Features { get; }
	}

	public sealed class HiddenStateBelief
	{
		public HiddenStateBelief(int viewerPlayerId, int hiddenPlayerId, int observedHandSize, int observedDeckCount,
			IDictionary<string, int> unknownCounts, IDictionary<string, double> expectedHandCounts,
			IReadOnlyList<HiddenStateSample> samples)
		{
			ViewerPlayerId = viewerPlayerId;
			HiddenPlayerId = hiddenPlayerId;
			ObservedHandSize = observedHandSize;
			ObservedDeckCount = observedDeckCount;
			UnknownCounts = new Dictionary<string, int>(unknownCounts);
			ExpectedHandCounts = new Dictionary<string, double>(expectedHandCounts);
			Samples = samples;
		}

		public int ViewerPlayerId { get; }
		public int HiddenPlayerId { get; }
		public int ObservedHandSize { get; }
		public int ObservedDeckCount { get; }
		public IReadOnlyDictionary<string, int> UnknownCounts { get; }
		public IReadOnlyDictionary<string, double> ExpectedHandCounts { get; }
		public IReadOnlyList<HiddenStateSample> Samples { get; }

		public double ExpectedHandCount(string cardName)
		{
			return ExpectedHandCounts
				.Where(kvp => Cards.FromId(kvp.Key).Name == cardName)
				.Sum(kvp => kvp.Value);
		}
	}

	public sealed class HiddenStateSample
	{
		public HiddenStateSample(IReadOnlyList<string> handIds, IReadOnlyList<string> deckIds, double weight)
		{
			HandIds = handIds;
			DeckIds = deckIds;
			Weight = weight;
		}

		public IReadOnlyList<string> HandIds { get; }
		public IReadOnlyList<string> DeckIds { get; }
		public double Weight { get; }
	}

	public sealed class FirebatNaxxHiddenStatePredictor : IHiddenStatePredictor
	{
		private readonly int _sampleCount;

		public FirebatNaxxHiddenStatePredictor(int sampleCount = 8)
		{
			_sampleCount = Math.Max(1, sampleCount);
		}

		public string Name => "firebat-naxx-hidden-state-predictor";

		public HiddenStateBelief Predict(Game game, int playerId)
		{
			Controller viewer = game.ControllerById(playerId);
			Controller hidden = viewer.Opponent;
			Dictionary<string, int> unknownCounts = DeckCountsFor(hidden);
			SubtractPublicCards(unknownCounts, hidden);

			int unknownTotal = unknownCounts.Values.Sum();
			int handSize = hidden.HandZone.Count;
			var expectedHand = new Dictionary<string, double>();
			foreach (KeyValuePair<string, int> kvp in unknownCounts)
				expectedHand[kvp.Key] = unknownTotal == 0 ? 0 : kvp.Value * handSize / (double)unknownTotal;

			return new HiddenStateBelief(
				viewer.Id,
				hidden.Id,
				handSize,
				hidden.DeckZone.Count,
				unknownCounts,
				expectedHand,
				CreateSamples(game, unknownCounts, handSize));
		}

		private IReadOnlyList<HiddenStateSample> CreateSamples(Game game, Dictionary<string, int> unknownCounts, int handSize)
		{
			var samples = new List<HiddenStateSample>();
			List<string> expanded = Expand(unknownCounts);
			if (expanded.Count == 0)
				return samples;

			int seed = unchecked(game.Turn * 7919 + (int)game.Step * 104729 + expanded.Count * 31);
			for (int i = 0; i < _sampleCount; i++)
			{
				var rnd = new Random(seed + i * 997);
				List<string> pool = expanded.ToList();
				var hand = new List<string>();
				int cards = Math.Min(handSize, pool.Count);
				for (int j = 0; j < cards; j++)
				{
					int index = rnd.Next(pool.Count);
					hand.Add(pool[index]);
					pool.RemoveAt(index);
				}

				samples.Add(new HiddenStateSample(hand, pool, 1.0 / _sampleCount));
			}

			return samples;
		}

		private static Dictionary<string, int> DeckCountsFor(Controller controller)
		{
			IEnumerable<Card> deck = controller.HeroClass == CardClass.DRUID
				? Decks.FirebatNaxxComboDruid
				: Decks.FirebatNaxxZooWarlock;

			return deck
				.GroupBy(card => card.Id)
				.ToDictionary(group => group.Key, group => group.Count());
		}

		private static void SubtractPublicCards(Dictionary<string, int> counts, Controller hidden)
		{
			foreach (IPlayable card in hidden.BoardZone.Cast<IPlayable>().Concat(hidden.GraveyardZone))
				Subtract(counts, card.Card.Id);
		}

		private static void Subtract(Dictionary<string, int> counts, string cardId)
		{
			if (!counts.TryGetValue(cardId, out int count))
				return;
			if (count <= 1)
				counts.Remove(cardId);
			else
				counts[cardId] = count - 1;
		}

		private static List<string> Expand(Dictionary<string, int> counts)
		{
			var result = new List<string>();
			foreach (KeyValuePair<string, int> kvp in counts.OrderBy(kvp => kvp.Key))
				for (int i = 0; i < kvp.Value; i++)
					result.Add(kvp.Key);
			return result;
		}
	}

	public sealed class FirebatNaxxPolicyValueNet : IPolicyValueNet
	{
		private readonly FirebatNaxxSide _side;
		private readonly bool _fullInformation;
		private readonly IHiddenStatePredictor _hiddenStatePredictor;
		private readonly IEvaluator _legalEvaluator;

		public FirebatNaxxPolicyValueNet(FirebatNaxxSide side, bool fullInformation = false, IHiddenStatePredictor hiddenStatePredictor = null)
		{
			_side = side;
			_fullInformation = fullInformation;
			_hiddenStatePredictor = hiddenStatePredictor ?? new FirebatNaxxHiddenStatePredictor();
			_legalEvaluator = side == FirebatNaxxSide.ComboDruid
				? (IEvaluator)new FirebatNaxxDruidEvaluator()
				: new FirebatNaxxZooEvaluator();
		}

		public string Name => _fullInformation
			? $"full-info-{_side.ToString().ToLowerInvariant()}-policy-value-net"
			: $"legal-{_side.ToString().ToLowerInvariant()}-policy-value-net";

		public PolicyValuePrediction Predict(Game game, int playerId, IReadOnlyList<PlayerTask> legalActions)
		{
			Controller c = game.ControllerById(playerId);
			Controller op = c.Opponent;
			EvaluationResult eval = _legalEvaluator.Evaluate(game, playerId);
			var features = eval.Features.ToDictionary(kvp => kvp.Key, kvp => kvp.Value / 1000.0);

			double valueScore = eval.Score / 6500.0;
			if (_fullInformation)
				valueScore += FullInformationAdjustment(c, op, features);
			else
				valueScore += BeliefAdjustment(game, playerId, features);

			Dictionary<string, double> priors = legalActions == null
				? new Dictionary<string, double>()
				: BuildActionPriors(c, legalActions);

			return new PolicyValuePrediction(Math.Tanh(valueScore), priors, features);
		}

		private double FullInformationAdjustment(Controller c, Controller op, IDictionary<string, double> features)
		{
			double ownReach = _side == FirebatNaxxSide.ComboDruid ? DruidReachFromHand(c) : ZooReachFromHand(c);
			double opponentReach = _side == FirebatNaxxSide.ComboDruid ? ZooReachFromHand(op) : DruidReachFromHand(op);
			double ownOuts = _side == FirebatNaxxSide.ComboDruid ? CountInDeck(c, "Savage Roar") + CountInDeck(c, "Force of Nature") : CountInDeck(c, "Soulfire") + CountInDeck(c, "Doomguard");
			double opponentOuts = _side == FirebatNaxxSide.ComboDruid ? CountInDeck(op, "Soulfire") + CountInDeck(op, "Doomguard") : CountInDeck(op, "Savage Roar") + CountInDeck(op, "Force of Nature");

			features["full_info_own_reach"] = ownReach;
			features["full_info_opponent_reach"] = opponentReach;
			features["full_info_own_outs"] = ownOuts;
			features["full_info_opponent_outs"] = opponentOuts;

			return ownReach * 0.10 - opponentReach * 0.13 + ownOuts * 0.04 - opponentOuts * 0.05;
		}

		private double BeliefAdjustment(Game game, int playerId, IDictionary<string, double> features)
		{
			HiddenStateBelief belief = _hiddenStatePredictor.Predict(game, playerId);
			double expectedOpponentReach = _side == FirebatNaxxSide.ComboDruid
				? belief.ExpectedHandCount("Soulfire") * 4 + belief.ExpectedHandCount("Power Overwhelming") * 4 + belief.ExpectedHandCount("Doomguard") * 5
				: belief.ExpectedHandCount("Force of Nature") * 6 + belief.ExpectedHandCount("Savage Roar") * 8;

			features["belief_hidden_hand"] = belief.ObservedHandSize;
			features["belief_unknown_cards"] = belief.UnknownCounts.Values.Sum();
			features["belief_expected_opponent_reach"] = expectedOpponentReach;

			return -expectedOpponentReach * 0.08;
		}

		private Dictionary<string, double> BuildActionPriors(Controller c, IReadOnlyList<PlayerTask> legalActions)
		{
			var raw = new Dictionary<string, double>();
			foreach (PlayerTask action in legalActions)
				raw[ActionKey(action)] = Math.Exp(ActionLogit(c, action));

			double total = raw.Values.Sum();
			if (total <= 0)
				return raw.ToDictionary(kvp => kvp.Key, kvp => 1.0 / Math.Max(1, raw.Count));

			return raw.ToDictionary(kvp => kvp.Key, kvp => kvp.Value / total);
		}

		private double ActionLogit(Controller c, PlayerTask action)
		{
			switch (action.PlayerTaskType)
			{
				case PlayerTaskType.END_TURN:
					return -1.8 + c.RemainingMana * -0.10;
				case PlayerTaskType.MINION_ATTACK:
				case PlayerTaskType.HERO_ATTACK:
					return AttackLogit(c, action);
				case PlayerTaskType.HERO_POWER:
					return _side == FirebatNaxxSide.ZooWarlock ? 0.15 + c.RemainingMana * 0.03 : -0.25;
				case PlayerTaskType.PLAY_CARD:
					return PlayCardLogit(c, action);
				default:
					return -2.0;
			}
		}

		private double AttackLogit(Controller c, PlayerTask action)
		{
			if (action.Target == c.Opponent.Hero)
				return _side == FirebatNaxxSide.ZooWarlock ? 0.85 : 0.35;
			return _side == FirebatNaxxSide.ZooWarlock ? 0.25 : 0.50;
		}

		private double PlayCardLogit(Controller c, PlayerTask action)
		{
			if (action.Source == null)
				return 0;

			Card card = action.Source.Card;
			double curve = Math.Max(0, 4 - card.Cost) * 0.10;
			if (_side == FirebatNaxxSide.ComboDruid)
			{
				if (card.Name == "Wild Growth" && c.BaseMana < 7)
					return 1.4;
				if (card.Name == "Innervate")
					return 0.85;
				if (card.Name == "Swipe" || card.Name == "Wrath")
					return action.Target == null ? 0.10 : 0.75;
				if (card.Name == "Force of Nature" || card.Name == "Savage Roar")
					return c.Opponent.Hero.Health <= 16 ? 1.10 : -0.35;
				return 0.35 + curve;
			}

			if (card.Cost <= Math.Max(1, c.BaseMana))
				return 0.70 + curve;
			if (card.Name == "Soulfire" || card.Name == "Power Overwhelming" || card.Name == "Doomguard")
				return c.Opponent.Hero.Health <= 12 ? 1.20 : 0.10;
			return 0.25 + curve;
		}

		public static string ActionKey(PlayerTask action)
		{
			return action.FullPrint();
		}

		private static int CountInDeck(Controller c, string name)
		{
			return c.DeckZone.Count(card => card.Card.Name == name);
		}

		private static int CountInHand(Controller c, string name)
		{
			return c.HandZone.Count(card => card.Card.Name == name);
		}

		private static int DruidReachFromHand(Controller c)
		{
			int force = CountInHand(c, "Force of Nature");
			int roars = CountInHand(c, "Savage Roar");
			return force > 0 && roars > 0 ? 6 + roars * 8 : 0;
		}

		private static int ZooReachFromHand(Controller c)
		{
			return CountInHand(c, "Soulfire") * 4
			       + CountInHand(c, "Power Overwhelming") * 4
			       + CountInHand(c, "Doomguard") * 5
			       + CountInHand(c, "Abusive Sergeant") * 2
			       + CountInHand(c, "Dark Iron Dwarf") * 2;
		}
	}

	public sealed class PolicyValueEvaluator : IEvaluator
	{
		private readonly IPolicyValueNet _net;

		public PolicyValueEvaluator(IPolicyValueNet net)
		{
			_net = net;
		}

		public string Name => _net.Name + " evaluator";

		public EvaluationResult Evaluate(Game game, int playerId)
		{
			IReadOnlyList<PlayerTask> legalActions = game.State == State.RUNNING && game.CurrentPlayer.Id == playerId
				? game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).ToList()
				: new List<PlayerTask>();
			PolicyValuePrediction prediction = _net.Predict(game, playerId, legalActions);
			return new EvaluationResult((int)(prediction.Value * 100000), prediction.Features.ToDictionary(kvp => kvp.Key, kvp => (int)(kvp.Value * 1000)));
		}
	}
}
