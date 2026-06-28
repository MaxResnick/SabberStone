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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class RandomRolloutDatasetConfig
	{
		public int Games { get; set; } = 100;
		public long Seed { get; set; } = 1;
		public int MaxTurns { get; set; } = 80;
		public int MaxActionsPerTurn { get; set; } = 80;
		public bool RecordTurnEndSnapshots { get; set; } = true;
		public string OutputPath { get; set; } = "firebat-naxx-random-rollouts.jsonl";
	}

	public sealed class RandomRolloutDatasetResult : IRolloutDatasetResult
	{
		public int Games { get; set; }
		public int CompletedGames { get; set; }
		public int UnfinishedGames { get; set; }
		public int Errors { get; set; }
		public int Snapshots { get; set; }
		public int LegalValueRows { get; set; }
		public int FullInfoValueRows { get; set; }
		public int HiddenStateRows { get; set; }
		public int PolicyRows { get; set; }
		public int RowsWritten => LegalValueRows + FullInfoValueRows + HiddenStateRows + PolicyRows;
		public int ActionsPlayed { get; set; }
		public int CappedTurns { get; set; }
		public string OutputPath { get; set; }
	}

	public interface IRolloutDatasetResult
	{
		int Snapshots { get; set; }
		int LegalValueRows { get; set; }
		int FullInfoValueRows { get; set; }
		int HiddenStateRows { get; set; }
		int PolicyRows { get; set; }
	}

	public static class RandomRolloutDatasetGenerator
	{
		private const string Schema = "firebat_naxx_random_rollout_v1";
		private const string PolicyName = "uniform-random-actions-until-end-turn";

		public static RandomRolloutDatasetResult Generate(RandomRolloutDatasetConfig config)
		{
			if (config == null)
				throw new ArgumentNullException(nameof(config));
			if (config.Games < 1)
				throw new ArgumentOutOfRangeException(nameof(config.Games), "Games must be positive.");
			if (config.MaxTurns < 1)
				throw new ArgumentOutOfRangeException(nameof(config.MaxTurns), "MaxTurns must be positive.");
			if (config.MaxActionsPerTurn < 1)
				throw new ArgumentOutOfRangeException(nameof(config.MaxActionsPerTurn), "MaxActionsPerTurn must be positive.");

			string outputPath = Path.GetFullPath(config.OutputPath ?? "firebat-naxx-random-rollouts.jsonl");
			string directory = Path.GetDirectoryName(outputPath);
			if (!String.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			var result = new RandomRolloutDatasetResult
			{
				Games = config.Games,
				OutputPath = outputPath
			};

			using (var writer = new StreamWriter(outputPath, false, new UTF8Encoding(false)))
			{
				for (int i = 0; i < config.Games; i++)
				{
					long gameSeed = config.Seed + i;
					try
					{
						RunGame(config, gameSeed, writer, result);
					}
					catch
					{
						result.Errors++;
					}
				}
			}

			return result;
		}

		private static void RunGame(RandomRolloutDatasetConfig config, long seed, TextWriter writer, RandomRolloutDatasetResult result)
		{
			var snapshots = new List<RolloutSnapshot>();
			var rng = new Random(unchecked((int)(seed * 1103515245 + 12345)));
			Game game = FirebatNaxxGameFactory.Create(seed);
			game.StartGame();
			ApplyRandomMulligan(game, game.Player1, rng);
			ApplyRandomMulligan(game, game.Player2, rng);
			game.MainReady();

			while (game.State == State.RUNNING && game.Turn <= config.MaxTurns)
			{
				Controller player = game.CurrentPlayer;
				snapshots.Add(CaptureSnapshot(game, seed, player, "turn_start"));
				RandomTurnStats turnStats = PlayRandomTurn(game, rng, config.MaxActionsPerTurn, config.RecordTurnEndSnapshots
					? () =>
					{
						if (game.State == State.RUNNING && game.CurrentPlayer == player)
							snapshots.Add(CaptureSnapshot(game, seed, player, "turn_end"));
					}
					: (Action)null);

				result.ActionsPlayed += turnStats.ActionsPlayed;
				if (turnStats.Capped)
					result.CappedTurns++;
			}

			if (game.State == State.COMPLETE)
				result.CompletedGames++;
			else
				result.UnfinishedGames++;

			foreach (RolloutSnapshot snapshot in snapshots)
				WriteRows(writer, snapshot, ValueFor(game, snapshot.PlayerId), ResultNameFor(game, snapshot.PlayerId), PolicyName, result);
		}

		private static void ApplyRandomMulligan(Game game, Controller controller, Random rng)
		{
			if (controller.Choice == null)
				return;

			List<int> choices = controller.Choice.Choices
				.Where(_ => rng.Next(2) == 0)
				.ToList();
			game.Process(ChooseTask.Mulligan(controller, choices));
		}

		private static RandomTurnStats PlayRandomTurn(Game game, Random rng, int maxActions, Action captureBeforeEndTurn)
		{
			int actions = 0;
			bool capped = false;
			while (game.State == State.RUNNING)
			{
				List<PlayerTask> options = game.CurrentPlayer.Options();
				List<PlayerTask> playable = options
					.Where(task => !(task is EndTurnTask) && !(task is ConcedeTask))
					.ToList();

				if (playable.Count == 0)
				{
					captureBeforeEndTurn?.Invoke();
					PlayerTask endTurn = options.FirstOrDefault(task => task is EndTurnTask);
					if (endTurn != null)
						game.Process(endTurn);
					break;
				}

				if (actions >= maxActions)
				{
					capped = true;
					break;
				}

				PlayerTask action = playable[rng.Next(playable.Count)];
				if (!game.Process(action))
					break;
				actions++;
			}

			return new RandomTurnStats(actions, capped);
		}

		internal static RolloutSnapshot CaptureSnapshot(Game game, long seed, Controller viewer, string phase)
		{
			Controller opponent = viewer.Opponent;
			return new RolloutSnapshot
			{
				GameSeed = seed,
				Turn = game.Turn,
				Step = game.Step.ToString(),
				Phase = phase,
				PlayerId = viewer.Id,
				Side = SideName(viewer),
				LegalObservationJson = SerializeObservation(game, viewer, false),
				FullInfoObservationJson = SerializeObservation(game, viewer, true),
				HiddenTargetJson = SerializeHiddenTarget(opponent)
			};
		}

		internal static void WriteRows(TextWriter writer, RolloutSnapshot snapshot, int value, string resultName, string policyName, IRolloutDatasetResult result)
		{
			writer.WriteLine(BuildValueRow("legal_value", snapshot, value, resultName, snapshot.LegalObservationJson, policyName));
			result.LegalValueRows++;
			writer.WriteLine(BuildValueRow("full_info_value", snapshot, value, resultName, snapshot.FullInfoObservationJson, policyName));
			result.FullInfoValueRows++;
			writer.WriteLine(BuildHiddenStateRow(snapshot, policyName));
			result.HiddenStateRows++;
			result.Snapshots++;
		}

		internal static bool WritePolicyRow(TextWriter writer, RolloutSnapshot snapshot, IReadOnlyList<PlayerTask> legalActions, PlayerTask selectedAction, string policyName, IRolloutDatasetResult result)
		{
			return WritePolicyRow(writer, snapshot, legalActions, selectedAction, null, policyName, result);
		}

		internal static bool WritePolicyRow(TextWriter writer, RolloutSnapshot snapshot, IReadOnlyList<PlayerTask> legalActions, PlayerTask selectedAction,
			IReadOnlyDictionary<string, double> actionTargets, string policyName, IRolloutDatasetResult result)
		{
			if (writer == null || snapshot == null || selectedAction == null || legalActions == null || legalActions.Count == 0)
				return false;

			string selectedKey = FirebatNaxxPolicyValueNet.ActionKey(selectedAction);
			var legal = legalActions.Where(action => !(action is ConcedeTask)).ToList();
			if (!legal.Any(action => FirebatNaxxPolicyValueNet.ActionKey(action) == selectedKey))
				return false;

			Dictionary<string, double> targets = BuildPolicyTargets(legal, selectedKey, actionTargets);
			if (targets.Count == 0)
				return false;

			writer.WriteLine(BuildPolicyRow(snapshot, legal, selectedKey, targets, policyName));
			result.PolicyRows++;
			return true;
		}

		private static Dictionary<string, double> BuildPolicyTargets(IReadOnlyList<PlayerTask> legalActions, string selectedKey, IReadOnlyDictionary<string, double> actionTargets)
		{
			var targets = new Dictionary<string, double>();
			if (actionTargets != null && actionTargets.Count > 0)
			{
				foreach (PlayerTask action in legalActions)
				{
					string key = FirebatNaxxPolicyValueNet.ActionKey(action);
					if (actionTargets.TryGetValue(key, out double target) && target > 0)
						targets[key] = target;
				}
			}

			if (targets.Count == 0)
				targets[selectedKey] = 1.0;

			double total = targets.Values.Sum();
			if (total <= 0)
				return new Dictionary<string, double>();
			return targets.ToDictionary(kvp => kvp.Key, kvp => kvp.Value / total);
		}

		private static string BuildValueRow(string kind, RolloutSnapshot snapshot, int value, string resultName, string observationJson, string policyName)
		{
			var sb = new StringBuilder();
			sb.Append('{');
			AppendCommonFields(sb, kind, snapshot, policyName);
			sb.Append(",\"value\":").Append(value.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"result\":");
			AppendString(sb, resultName);
			sb.Append(",\"observation\":").Append(observationJson);
			sb.Append('}');
			return sb.ToString();
		}

		private static string BuildHiddenStateRow(RolloutSnapshot snapshot, string policyName)
		{
			var sb = new StringBuilder();
			sb.Append('{');
			AppendCommonFields(sb, "hidden_state", snapshot, policyName);
			sb.Append(",\"observation\":").Append(snapshot.LegalObservationJson);
			sb.Append(",\"target\":").Append(snapshot.HiddenTargetJson);
			sb.Append('}');
			return sb.ToString();
		}

		private static string BuildPolicyRow(RolloutSnapshot snapshot, IReadOnlyList<PlayerTask> legalActions, string selectedKey, IReadOnlyDictionary<string, double> targets, string policyName)
		{
			var sb = new StringBuilder();
			sb.Append('{');
			AppendCommonFields(sb, "policy", snapshot, policyName);
			sb.Append(",\"selectedAction\":");
			AppendString(sb, selectedKey);
			sb.Append(",\"legalActions\":[");
			for (int i = 0; i < legalActions.Count; i++)
			{
				PlayerTask action = legalActions[i];
				if (i > 0)
					sb.Append(',');
				string key = FirebatNaxxPolicyValueNet.ActionKey(action);
				sb.Append('{');
				sb.Append("\"key\":");
				AppendString(sb, key);
				double target = targets.TryGetValue(key, out double value) ? value : 0;
				sb.Append(",\"target\":").Append(target.ToString(CultureInfo.InvariantCulture));
				sb.Append(",\"features\":");
				AppendFeatureObject(sb, FirebatNaxxActionFeatureExtractor.Extract(action.Game, snapshot.PlayerId, action));
				sb.Append('}');
			}
			sb.Append(']');
			sb.Append('}');
			return sb.ToString();
		}

		private static void AppendCommonFields(StringBuilder sb, string kind, RolloutSnapshot snapshot, string policyName)
		{
			sb.Append("\"schema\":");
			AppendString(sb, Schema);
			sb.Append(",\"kind\":");
			AppendString(sb, kind);
			sb.Append(",\"policy\":");
			AppendString(sb, policyName);
			sb.Append(",\"gameSeed\":").Append(snapshot.GameSeed.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"turn\":").Append(snapshot.Turn.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"step\":");
			AppendString(sb, snapshot.Step);
			sb.Append(",\"phase\":");
			AppendString(sb, snapshot.Phase);
			sb.Append(",\"playerId\":").Append(snapshot.PlayerId.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"side\":");
			AppendString(sb, snapshot.Side);
		}

		private static string SerializeObservation(Game game, Controller viewer, bool fullInformation)
		{
			var sb = new StringBuilder();
			sb.Append('{');
			sb.Append("\"currentPlayerId\":").Append(game.CurrentPlayer.Id.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"turn\":").Append(game.Turn.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"step\":");
			AppendString(sb, game.Step.ToString());
			sb.Append(",\"viewer\":");
			AppendControllerObservation(sb, viewer, true, true, fullInformation);
			sb.Append(",\"opponent\":");
			AppendControllerObservation(sb, viewer.Opponent, fullInformation, fullInformation, fullInformation);
			sb.Append(",\"legalActions\":");
			AppendStringArray(sb, game.State == State.RUNNING && game.CurrentPlayer == viewer
				? viewer.Options().Where(task => !(task is ConcedeTask)).Select(task => task.FullPrint())
				: Enumerable.Empty<string>());
			sb.Append('}');
			return sb.ToString();
		}

		private static void AppendControllerObservation(StringBuilder sb, Controller controller, bool revealHand, bool revealDeck, bool preserveDeckOrder)
		{
			sb.Append('{');
			sb.Append("\"playerId\":").Append(controller.Id.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"side\":");
			AppendString(sb, SideName(controller));
			sb.Append(",\"heroHealth\":").Append(controller.Hero.Health.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"heroArmor\":").Append(controller.Hero.Armor.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"baseMana\":").Append(controller.BaseMana.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"remainingMana\":").Append(controller.RemainingMana.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"handCount\":").Append(controller.HandZone.Count.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"deckCount\":").Append(controller.DeckZone.Count.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"board\":");
			AppendBoard(sb, controller);
			sb.Append(",\"graveyard\":");
			AppendStringArray(sb, controller.GraveyardZone.Select(card => card.Card.Id));

			if (revealHand)
			{
				sb.Append(",\"handIds\":");
				AppendStringArray(sb, controller.HandZone.Select(card => card.Card.Id));
			}

			if (revealDeck)
			{
				sb.Append(",\"deckIds\":");
				IEnumerable<string> deckIds = controller.DeckZone.Select(card => card.Card.Id);
				AppendStringArray(sb, preserveDeckOrder ? deckIds : deckIds.OrderBy(id => id, StringComparer.Ordinal));
			}

			sb.Append('}');
		}

		private static void AppendBoard(StringBuilder sb, Controller controller)
		{
			sb.Append('[');
			bool first = true;
			foreach (Minion minion in controller.BoardZone)
			{
				if (!first)
					sb.Append(',');
				first = false;
				sb.Append('{');
				sb.Append("\"id\":");
				AppendString(sb, minion.Card.Id);
				sb.Append(",\"attack\":").Append(minion.AttackDamage.ToString(CultureInfo.InvariantCulture));
				sb.Append(",\"health\":").Append(minion.Health.ToString(CultureInfo.InvariantCulture));
				sb.Append(",\"taunt\":").Append(minion.HasTaunt ? "true" : "false");
				sb.Append(",\"charge\":").Append(minion.HasCharge ? "true" : "false");
				sb.Append(",\"stealth\":").Append(minion.HasStealth ? "true" : "false");
				sb.Append('}');
			}
			sb.Append(']');
		}

		private static string SerializeHiddenTarget(Controller hidden)
		{
			var sb = new StringBuilder();
			sb.Append('{');
			sb.Append("\"hiddenPlayerId\":").Append(hidden.Id.ToString(CultureInfo.InvariantCulture));
			sb.Append(",\"handIds\":");
			AppendStringArray(sb, hidden.HandZone.Select(card => card.Card.Id));
			sb.Append(",\"deckIds\":");
			AppendStringArray(sb, hidden.DeckZone.Select(card => card.Card.Id));
			sb.Append('}');
			return sb.ToString();
		}

		internal static int ValueFor(Game game, int playerId)
		{
			Controller player = game.ControllerById(playerId);
			if (player.PlayState == PlayState.WON)
				return 1;
			if (player.PlayState == PlayState.LOST || player.PlayState == PlayState.CONCEDED)
				return -1;
			return 0;
		}

		internal static string ResultNameFor(Game game, int playerId)
		{
			return game.ControllerById(playerId).PlayState.ToString();
		}

		private static string SideName(Controller controller)
		{
			return controller.HeroClass == CardClass.DRUID ? "combo_druid" : "zoo_warlock";
		}

		private static void AppendStringArray(StringBuilder sb, IEnumerable<string> values)
		{
			sb.Append('[');
			bool first = true;
			foreach (string value in values)
			{
				if (!first)
					sb.Append(',');
				first = false;
				AppendString(sb, value);
			}
			sb.Append(']');
		}

		private static void AppendFeatureObject(StringBuilder sb, IReadOnlyDictionary<string, double> features)
		{
			sb.Append('{');
			bool first = true;
			foreach (KeyValuePair<string, double> feature in features
				.Where(kvp => kvp.Value != 0)
				.OrderBy(kvp => kvp.Key, StringComparer.Ordinal))
			{
				if (!first)
					sb.Append(',');
				first = false;
				AppendString(sb, feature.Key);
				sb.Append(':').Append(feature.Value.ToString(CultureInfo.InvariantCulture));
			}
			sb.Append('}');
		}

		private static void AppendString(StringBuilder sb, string value)
		{
			if (value == null)
			{
				sb.Append("null");
				return;
			}

			sb.Append('"');
			foreach (char c in value)
			{
				switch (c)
				{
					case '\\':
						sb.Append("\\\\");
						break;
					case '"':
						sb.Append("\\\"");
						break;
					case '\n':
						sb.Append("\\n");
						break;
					case '\r':
						sb.Append("\\r");
						break;
					case '\t':
						sb.Append("\\t");
						break;
					default:
						if (c < 32)
							sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
						else
							sb.Append(c);
						break;
				}
			}
			sb.Append('"');
		}

		internal sealed class RolloutSnapshot
		{
			public long GameSeed { get; set; }
			public int Turn { get; set; }
			public string Step { get; set; }
			public string Phase { get; set; }
			public int PlayerId { get; set; }
			public string Side { get; set; }
			public string LegalObservationJson { get; set; }
			public string FullInfoObservationJson { get; set; }
			public string HiddenTargetJson { get; set; }
		}

		private sealed class RandomTurnStats
		{
			public RandomTurnStats(int actionsPlayed, bool capped)
			{
				ActionsPlayed = actionsPlayed;
				Capped = capped;
			}

			public int ActionsPlayed { get; }
			public bool Capped { get; }
		}
	}
}
