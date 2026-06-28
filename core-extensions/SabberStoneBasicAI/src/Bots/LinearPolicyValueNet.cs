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
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using SabberStoneBasicAI.Meta;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class LinearPolicyValueNet : IPolicyValueNet
	{
		private readonly LinearValueModel _model;
		private readonly LinearPolicyModel _policyModel;
		private readonly bool _fullInformation;

		public LinearPolicyValueNet(string path, FirebatNaxxSide side, bool fullInformation = false)
		{
			LinearValueModelBundle bundle = LinearValueModelBundle.Load(path);
			string sideName = SideName(side);
			_model = bundle.Find(fullInformation ? "full_info_value" : "legal_value", sideName);
			_policyModel = bundle.FindPolicy("legal_policy", sideName);
			_fullInformation = fullInformation;
			Name = $"linear-{_model.Kind}-{_model.Side}-policy-value-net";
		}

		public string Name { get; }

		public PolicyValuePrediction Predict(Game game, int playerId, IReadOnlyList<PlayerTask> legalActions)
		{
			Dictionary<string, double> featureMap = FirebatNaxxFeatureExtractor.Extract(game, playerId, _fullInformation);
			double value = _model.Evaluate(featureMap);
			return new PolicyValuePrediction(value, BuildPriors(game, playerId, legalActions), featureMap);
		}

		private Dictionary<string, double> BuildPriors(Game game, int playerId, IReadOnlyList<PlayerTask> legalActions)
		{
			if (_policyModel == null)
				return UniformPriors(legalActions);
			if (legalActions == null || legalActions.Count == 0)
				return new Dictionary<string, double>();

			var logits = new List<KeyValuePair<string, double>>();
			double maxLogit = double.NegativeInfinity;
			foreach (PlayerTask action in legalActions)
			{
				string key = FirebatNaxxPolicyValueNet.ActionKey(action);
				double logit = _policyModel.Evaluate(FirebatNaxxActionFeatureExtractor.Extract(game, playerId, action));
				logits.Add(new KeyValuePair<string, double>(key, logit));
				if (logit > maxLogit)
					maxLogit = logit;
			}

			double total = 0;
			var raw = new Dictionary<string, double>();
			foreach (KeyValuePair<string, double> entry in logits)
			{
				double value = Math.Exp(Math.Max(-40.0, entry.Value - maxLogit));
				raw[entry.Key] = value;
				total += value;
			}

			if (total <= 0)
				return UniformPriors(legalActions);
			return raw.ToDictionary(kvp => kvp.Key, kvp => kvp.Value / total);
		}

		private static Dictionary<string, double> UniformPriors(IReadOnlyList<PlayerTask> legalActions)
		{
			if (legalActions == null || legalActions.Count == 0)
				return new Dictionary<string, double>();

			double prior = 1.0 / legalActions.Count;
			var result = new Dictionary<string, double>();
			foreach (PlayerTask action in legalActions)
				result[FirebatNaxxPolicyValueNet.ActionKey(action)] = prior;
			return result;
		}

		private static string SideName(FirebatNaxxSide side)
		{
			return side == FirebatNaxxSide.ComboDruid ? "combo_druid" : "zoo_warlock";
		}
	}

	public sealed class LinearValueModel
	{
		public LinearValueModel(string kind, string side, IReadOnlyList<string> featureSchema, IReadOnlyList<double> weights)
		{
			Kind = kind;
			Side = side;
			FeatureSchema = featureSchema;
			Weights = weights;
		}

		public string Kind { get; }
		public string Side { get; }
		public IReadOnlyList<string> FeatureSchema { get; }
		public IReadOnlyList<double> Weights { get; }

		public double Evaluate(IReadOnlyDictionary<string, double> features)
		{
			double score = 0;
			for (int i = 0; i < FeatureSchema.Count && i < Weights.Count; i++)
			{
				if (features.TryGetValue(FeatureSchema[i], out double value))
					score += value * Weights[i];
			}
			return Math.Tanh(score);
		}
	}

	public sealed class LinearValueModelBundle
	{
		private readonly List<LinearValueModel> _models;
		private readonly List<LinearPolicyModel> _policyModels;

		private LinearValueModelBundle(List<LinearValueModel> models, List<LinearPolicyModel> policyModels)
		{
			_models = models;
			_policyModels = policyModels;
		}

		public static LinearValueModelBundle Load(string path)
		{
			if (String.IsNullOrWhiteSpace(path))
				throw new ArgumentException("Model path is required.", nameof(path));
			if (!File.Exists(path))
				throw new FileNotFoundException("Value model file not found.", path);

			var serializer = new DataContractJsonSerializer(typeof(LinearValueModelFile));
			using (FileStream stream = File.OpenRead(path))
			{
				var file = (LinearValueModelFile)serializer.ReadObject(stream);
				if (file == null || file.FeatureSchema == null || file.Models == null)
					throw new InvalidOperationException("Invalid linear value model file.");

				var models = file.Models.Select(model =>
				{
					if (model.Weights == null || model.Weights.Length != file.FeatureSchema.Length)
						throw new InvalidOperationException($"Model {model.Kind}:{model.Side} has {model.Weights?.Length ?? 0} weights for {file.FeatureSchema.Length} features.");
					return new LinearValueModel(model.Kind, model.Side, file.FeatureSchema, model.Weights);
				}).ToList();

				var policyModels = new List<LinearPolicyModel>();
				if (file.PolicyModels != null && file.PolicyModels.Length > 0)
				{
					if (file.ActionFeatureSchema == null || file.ActionFeatureSchema.Length == 0)
						throw new InvalidOperationException("Policy models require actionFeatureSchema.");
					policyModels = file.PolicyModels.Select(model =>
					{
						if (model.Weights == null || model.Weights.Length != file.ActionFeatureSchema.Length)
							throw new InvalidOperationException($"Policy model {model.Kind}:{model.Side} has {model.Weights?.Length ?? 0} weights for {file.ActionFeatureSchema.Length} action features.");
						return new LinearPolicyModel(model.Kind, model.Side, file.ActionFeatureSchema, model.Weights);
					}).ToList();
				}

				return new LinearValueModelBundle(models, policyModels);
			}
		}

		public LinearValueModel Find(string kind, string side)
		{
			LinearValueModel model = _models.FirstOrDefault(m => m.Kind == kind && m.Side == side);
			if (model == null)
				throw new InvalidOperationException($"Model file does not contain {kind}:{side}.");
			return model;
		}

		public LinearPolicyModel FindPolicy(string kind, string side)
		{
			return _policyModels.FirstOrDefault(m => m.Kind == kind && m.Side == side);
		}
	}

	public sealed class LinearPolicyModel
	{
		public LinearPolicyModel(string kind, string side, IReadOnlyList<string> actionFeatureSchema, IReadOnlyList<double> weights)
		{
			Kind = kind;
			Side = side;
			ActionFeatureSchema = actionFeatureSchema;
			Weights = weights;
		}

		public string Kind { get; }
		public string Side { get; }
		public IReadOnlyList<string> ActionFeatureSchema { get; }
		public IReadOnlyList<double> Weights { get; }

		public double Evaluate(IReadOnlyDictionary<string, double> features)
		{
			double score = 0;
			for (int i = 0; i < ActionFeatureSchema.Count && i < Weights.Count; i++)
			{
				if (features.TryGetValue(ActionFeatureSchema[i], out double value))
					score += value * Weights[i];
			}
			return score;
		}
	}

	[DataContract]
	internal sealed class LinearValueModelFile
	{
		[DataMember(Name = "schema")]
		public string Schema { get; set; }

		[DataMember(Name = "featureSchema")]
		public string[] FeatureSchema { get; set; }

		[DataMember(Name = "actionFeatureSchema")]
		public string[] ActionFeatureSchema { get; set; }

		[DataMember(Name = "models")]
		public LinearValueModelRecord[] Models { get; set; }

		[DataMember(Name = "policyModels")]
		public LinearValueModelRecord[] PolicyModels { get; set; }
	}

	[DataContract]
	internal sealed class LinearValueModelRecord
	{
		[DataMember(Name = "kind")]
		public string Kind { get; set; }

		[DataMember(Name = "side")]
		public string Side { get; set; }

		[DataMember(Name = "weights")]
		public double[] Weights { get; set; }
	}

	public static class FirebatNaxxActionFeatureExtractor
	{
		private static readonly string[] CardIds = Decks.FirebatNaxxComboDruid
			.Concat(Decks.FirebatNaxxZooWarlock)
			.Select(card => card.Id)
			.Concat(new[] { "GAME_005" })
			.Distinct()
			.OrderBy(id => id, StringComparer.Ordinal)
			.ToArray();

		public static Dictionary<string, double> Extract(Game game, int playerId, PlayerTask action)
		{
			Controller viewer = game.ControllerById(playerId);
			var features = new Dictionary<string, double>
			{
				["bias"] = 1.0,
				["turn_norm"] = game.Turn / 20.0,
				["viewer_is_combo_druid"] = viewer.HeroClass == CardClass.DRUID ? 1.0 : 0.0,
				["viewer_is_zoo_warlock"] = viewer.HeroClass == CardClass.WARLOCK ? 1.0 : 0.0,
				["remaining_mana_norm"] = viewer.RemainingMana / 10.0,
				["base_mana_norm"] = viewer.BaseMana / 10.0,
				["board_count_norm"] = viewer.BoardZone.Count / 7.0,
				["opponent_board_count_norm"] = viewer.Opponent.BoardZone.Count / 7.0,
				[$"type_{action.PlayerTaskType.ToString().ToLowerInvariant()}"] = 1.0
			};

			AddSourceFeatures(features, viewer, action);
			AddTargetFeatures(features, viewer, action);
			if (action.ChooseOne == 1)
				features["choose_one_1"] = 1.0;
			if (action.ChooseOne == 2)
				features["choose_one_2"] = 1.0;
			if (action is EndTurnTask)
				features["end_turn_remaining_mana_norm"] = viewer.RemainingMana / 10.0;

			return features;
		}

		private static void AddSourceFeatures(Dictionary<string, double> features, Controller viewer, PlayerTask action)
		{
			if (action.Source == null)
				return;

			features[$"source_card_{action.Source.Card.Id}"] = 1.0;
			features[$"source_type_{action.Source.Card.Type.ToString().ToLowerInvariant()}"] = 1.0;
			features["source_cost_norm"] = action.Source.Cost / 10.0;
			features["remaining_mana_after_source_cost_norm"] = Math.Max(0, viewer.RemainingMana - action.Source.Cost) / 10.0;
			if (action.Source.Card.Cost == 0)
				features["source_zero_cost"] = 1.0;
			if (action.Source is Minion minion)
			{
				features["source_attack_norm"] = Math.Max(0, minion.AttackDamage) / 12.0;
				features["source_health_norm"] = Math.Max(0, minion.Health) / 12.0;
				if (minion.HasTaunt)
					features["source_taunt"] = 1.0;
				if (minion.HasCharge)
					features["source_charge"] = 1.0;
			}
		}

		private static void AddTargetFeatures(Dictionary<string, double> features, Controller viewer, PlayerTask action)
		{
			if (action.Target == null)
			{
				features["target_none"] = 1.0;
				return;
			}

			features["target_any"] = 1.0;
			if (action.Target.Controller == viewer)
				features["target_friendly"] = 1.0;
			else
				features["target_enemy"] = 1.0;

			if (action.Target == viewer.Opponent.Hero)
				features["target_enemy_hero"] = 1.0;
			else if (action.Target == viewer.Hero)
				features["target_friendly_hero"] = 1.0;
			else
				features["target_minion"] = 1.0;

			if (action.Target is Minion target)
			{
				features[$"target_card_{target.Card.Id}"] = 1.0;
				features["target_attack_norm"] = Math.Max(0, target.AttackDamage) / 12.0;
				features["target_health_norm"] = Math.Max(0, target.Health) / 12.0;
				if (target.HasTaunt)
					features["target_taunt"] = 1.0;
				if (target.Damage > 0)
					features["target_damaged"] = 1.0;
			}
		}

		public static IReadOnlyList<string> FeatureSchema { get; } = BuildFeatureSchema();

		private static IReadOnlyList<string> BuildFeatureSchema()
		{
			var features = new List<string>
			{
				"bias",
				"turn_norm",
				"viewer_is_combo_druid",
				"viewer_is_zoo_warlock",
				"remaining_mana_norm",
				"base_mana_norm",
				"board_count_norm",
				"opponent_board_count_norm",
				"type_choose",
				"type_end_turn",
				"type_hero_attack",
				"type_hero_power",
				"type_minion_attack",
				"type_play_card",
				"target_none",
				"target_any",
				"target_friendly",
				"target_enemy",
				"target_enemy_hero",
				"target_friendly_hero",
				"target_minion",
				"target_attack_norm",
				"target_health_norm",
				"target_taunt",
				"target_damaged",
				"source_type_minion",
				"source_type_spell",
				"source_type_weapon",
				"source_cost_norm",
				"source_attack_norm",
				"source_health_norm",
				"source_zero_cost",
				"source_taunt",
				"source_charge",
				"remaining_mana_after_source_cost_norm",
				"end_turn_remaining_mana_norm",
				"choose_one_1",
				"choose_one_2"
			};

			foreach (string cardId in CardIds)
				features.Add($"source_card_{cardId}");
			foreach (string cardId in CardIds)
				features.Add($"target_card_{cardId}");
			return features;
		}
	}

	public static class FirebatNaxxFeatureExtractor
	{
		private static readonly string[] CardIds = Decks.FirebatNaxxComboDruid
			.Concat(Decks.FirebatNaxxZooWarlock)
			.Select(card => card.Id)
			.Concat(new[] { "GAME_005" })
			.Distinct()
			.OrderBy(id => id, StringComparer.Ordinal)
			.ToArray();

		public static IReadOnlyList<string> FeatureSchema { get; } = BuildFeatureSchema();

		public static Dictionary<string, double> Extract(Game game, int playerId, bool fullInformation)
		{
			Controller viewer = game.ControllerById(playerId);
			Controller opponent = viewer.Opponent;
			var features = new Dictionary<string, double>
			{
				["bias"] = 1.0,
				["turn_norm"] = game.Turn / 20.0,
				["current_player_is_viewer"] = game.CurrentPlayer.Id == viewer.Id ? 1.0 : 0.0,
				["viewer_is_combo_druid"] = viewer.HeroClass == CardClass.DRUID ? 1.0 : 0.0,
				["viewer_is_zoo_warlock"] = viewer.HeroClass == CardClass.WARLOCK ? 1.0 : 0.0
			};

			AddControllerFeatures(features, "viewer", viewer, revealHand: true, revealDeck: true);
			AddControllerFeatures(features, "opponent", opponent, revealHand: fullInformation, revealDeck: fullInformation);
			features["hero_health_delta_norm"] = (viewer.Hero.Health + viewer.Hero.Armor - opponent.Hero.Health - opponent.Hero.Armor) / 30.0;
			features["board_attack_delta_norm"] = (BoardAttack(viewer) - BoardAttack(opponent)) / 30.0;
			features["board_health_delta_norm"] = (BoardHealth(viewer) - BoardHealth(opponent)) / 60.0;

			foreach (string name in FeatureSchema)
				if (!features.ContainsKey(name))
					features[name] = 0.0;

			return features;
		}

		private static IReadOnlyList<string> BuildFeatureSchema()
		{
			var features = new List<string>
			{
				"bias",
				"turn_norm",
				"current_player_is_viewer",
				"viewer_is_combo_druid",
				"viewer_is_zoo_warlock"
			};

			AddControllerSchema(features, "viewer");
			AddControllerSchema(features, "opponent");
			features.Add("hero_health_delta_norm");
			features.Add("board_attack_delta_norm");
			features.Add("board_health_delta_norm");

			foreach (string prefix in new[] { "viewer", "opponent" })
			foreach (string zone in new[] { "hand", "deck", "board", "graveyard" })
			foreach (string cardId in CardIds)
				features.Add($"{prefix}_{zone}_{cardId}");

			return features;
		}

		private static void AddControllerSchema(List<string> features, string prefix)
		{
			features.Add($"{prefix}_hero_health_norm");
			features.Add($"{prefix}_hero_armor_norm");
			features.Add($"{prefix}_base_mana_norm");
			features.Add($"{prefix}_remaining_mana_norm");
			features.Add($"{prefix}_hand_count_norm");
			features.Add($"{prefix}_deck_count_norm");
			features.Add($"{prefix}_board_count_norm");
			features.Add($"{prefix}_board_attack_norm");
			features.Add($"{prefix}_board_health_norm");
			features.Add($"{prefix}_taunt_count_norm");
		}

		private static void AddControllerFeatures(Dictionary<string, double> features, string prefix, Controller controller, bool revealHand, bool revealDeck)
		{
			features[$"{prefix}_hero_health_norm"] = controller.Hero.Health / 30.0;
			features[$"{prefix}_hero_armor_norm"] = controller.Hero.Armor / 30.0;
			features[$"{prefix}_base_mana_norm"] = controller.BaseMana / 10.0;
			features[$"{prefix}_remaining_mana_norm"] = controller.RemainingMana / 10.0;
			features[$"{prefix}_hand_count_norm"] = controller.HandZone.Count / 10.0;
			features[$"{prefix}_deck_count_norm"] = controller.DeckZone.Count / 30.0;
			features[$"{prefix}_board_count_norm"] = controller.BoardZone.Count / 7.0;
			features[$"{prefix}_board_attack_norm"] = BoardAttack(controller) / 30.0;
			features[$"{prefix}_board_health_norm"] = BoardHealth(controller) / 60.0;
			features[$"{prefix}_taunt_count_norm"] = controller.BoardZone.Count(minion => minion.HasTaunt) / 7.0;

			if (revealHand)
				AddCardCounts(features, $"{prefix}_hand", controller.HandZone.Select(card => card.Card.Id), 2.0);
			if (revealDeck)
				AddCardCounts(features, $"{prefix}_deck", controller.DeckZone.Select(card => card.Card.Id), 2.0);

			AddCardCounts(features, $"{prefix}_board", controller.BoardZone.Select(card => card.Card.Id), 2.0);
			AddCardCounts(features, $"{prefix}_graveyard", controller.GraveyardZone.Select(card => card.Card.Id), 2.0);
		}

		private static void AddCardCounts(Dictionary<string, double> features, string prefix, IEnumerable<string> cardIds, double normalizer)
		{
			foreach (IGrouping<string, string> group in cardIds.GroupBy(id => id))
				features[$"{prefix}_{group.Key}"] = group.Count() / normalizer;
		}

		private static int BoardAttack(Controller controller)
		{
			return controller.BoardZone.Sum(minion => Math.Max(0, minion.AttackDamage)) + controller.Hero.TotalAttackDamage;
		}

		private static int BoardHealth(Controller controller)
		{
			return controller.BoardZone.Sum(minion => Math.Max(0, minion.Health));
		}
	}
}
