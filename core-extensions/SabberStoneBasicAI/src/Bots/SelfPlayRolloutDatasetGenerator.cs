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
using System.Text;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class SelfPlayRolloutDatasetConfig
	{
		public int Games { get; set; } = 100;
		public long Seed { get; set; } = 1;
		public int MaxTurns { get; set; } = 80;
		public int MaxDecisions { get; set; } = 1000;
		public bool RecordTurnEndSnapshots { get; set; } = true;
		public string OutputPath { get; set; } = "firebat-naxx-selfplay-rollouts.jsonl";
		public string Policy { get; set; } = "baseline";
		public string WeightsPath { get; set; }
		public SearchConfig SearchConfig { get; set; } = new SearchConfig();
		public int ProgressIntervalGames { get; set; }
		public Action<SelfPlayRolloutProgress> Progress { get; set; }
	}

	public sealed class SelfPlayRolloutProgress
	{
		public int Games { get; set; }
		public int GamesProcessed { get; set; }
		public long LastGameSeed { get; set; }
		public TimeSpan Elapsed { get; set; }
		public SelfPlayRolloutDatasetResult Result { get; set; }
	}

	public sealed class SelfPlayRolloutDatasetResult : IRolloutDatasetResult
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
		public int Decisions { get; set; }
		public int DecisionCappedGames { get; set; }
		public int NodesVisited { get; set; }
		public TimeSpan SearchElapsed { get; set; }
		public string OutputPath { get; set; }
		public string PolicyName { get; set; }
		public double AverageMoveMs => Decisions == 0 ? 0 : SearchElapsed.TotalMilliseconds / Decisions;
	}

	public static class SelfPlayRolloutDatasetGenerator
	{
		public static SelfPlayRolloutDatasetResult Generate(SelfPlayRolloutDatasetConfig config)
		{
			if (config == null)
				throw new ArgumentNullException(nameof(config));
			if (config.Games < 1)
				throw new ArgumentOutOfRangeException(nameof(config.Games), "Games must be positive.");
			if (config.MaxTurns < 1)
				throw new ArgumentOutOfRangeException(nameof(config.MaxTurns), "MaxTurns must be positive.");
			if (config.MaxDecisions < 1)
				throw new ArgumentOutOfRangeException(nameof(config.MaxDecisions), "MaxDecisions must be positive.");
			if (config.SearchConfig == null)
				config.SearchConfig = new SearchConfig();

			FirebatNaxxPolicySet policies = FirebatNaxxPolicyFactory.Create(config.Policy, config.WeightsPath, "selfplay", config.Seed);
			string outputPath = Path.GetFullPath(config.OutputPath ?? "firebat-naxx-selfplay-rollouts.jsonl");
			string directory = Path.GetDirectoryName(outputPath);
			if (!String.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			var result = new SelfPlayRolloutDatasetResult
			{
				Games = config.Games,
				OutputPath = outputPath,
				PolicyName = policies.Name
			};

			DateTime started = DateTime.UtcNow;
			using (var writer = new StreamWriter(outputPath, false, new UTF8Encoding(false)))
			{
				for (int i = 0; i < config.Games; i++)
				{
					long gameSeed = config.Seed + i;
					try
					{
						RunGame(config, policies, gameSeed, writer, result);
					}
					catch
					{
						result.Errors++;
					}

					if (ShouldReportProgress(config, i + 1))
					{
						writer.Flush();
						config.Progress(new SelfPlayRolloutProgress
						{
							Games = config.Games,
							GamesProcessed = i + 1,
							LastGameSeed = gameSeed,
							Elapsed = DateTime.UtcNow - started,
							Result = result
						});
					}
				}
			}

			return result;
		}

		private static bool ShouldReportProgress(SelfPlayRolloutDatasetConfig config, int gamesProcessed)
		{
			if (config.Progress == null)
				return false;
			int interval = Math.Max(1, config.ProgressIntervalGames);
			return gamesProcessed == config.Games || gamesProcessed % interval == 0;
		}

		private static void RunGame(SelfPlayRolloutDatasetConfig config, FirebatNaxxPolicySet policies, long seed, TextWriter writer, SelfPlayRolloutDatasetResult result)
		{
			var snapshots = new List<RandomRolloutDatasetGenerator.RolloutSnapshot>();
			Game game = FirebatNaxxGameFactory.Create(seed);
			game.StartGame();
			ApplyMulligan(game, game.Player1, policies.Druid);
			ApplyMulligan(game, game.Player2, policies.Zoo);
			game.MainReady();

			int decisions = 0;
			while (game.State == State.RUNNING && game.Turn <= config.MaxTurns && decisions < config.MaxDecisions)
			{
				Controller player = game.CurrentPlayer;
				IBotPolicy currentPolicy = player == game.Player1 ? policies.Druid : policies.Zoo;
				IBotPolicy opponentPolicy = player == game.Player1 ? policies.Zoo : policies.Druid;
				int currentPlayerId = player.Id;

				RandomRolloutDatasetGenerator.RolloutSnapshot snapshot = RandomRolloutDatasetGenerator.CaptureSnapshot(game, seed, player, "turn_start");
				snapshots.Add(snapshot);
				List<PlayerTask> legalActions = player.Options().Where(task => !(task is ConcedeTask)).ToList();
				BotTurnDecision decision = currentPolicy.SelectTurn(game, player, new BotTurnContext(config.SearchConfig, opponentPolicy));
				decisions++;
				result.NodesVisited += decision.NodesVisited;
				result.SearchElapsed += decision.Elapsed;
				RandomRolloutDatasetGenerator.WritePolicyRow(writer, snapshot, legalActions, SelectedRootAction(decision, legalActions), decision.RootActionTargets, policies.Name, result);

				bool processed = ProcessDecision(game, currentPlayerId, decision, config.RecordTurnEndSnapshots
					? () =>
					{
						if (game.State == State.RUNNING && game.CurrentPlayer == player)
							snapshots.Add(RandomRolloutDatasetGenerator.CaptureSnapshot(game, seed, player, "turn_end"));
					}
					: (Action)null, result);

				if (!processed)
					break;
			}

			if (game.State == State.RUNNING && decisions >= config.MaxDecisions)
			{
				result.DecisionCappedGames++;
			}

			result.Decisions += decisions;
			if (game.State == State.COMPLETE)
				result.CompletedGames++;
			else
				result.UnfinishedGames++;

			foreach (RandomRolloutDatasetGenerator.RolloutSnapshot snapshot in snapshots)
				RandomRolloutDatasetGenerator.WriteRows(writer, snapshot, RandomRolloutDatasetGenerator.ValueFor(game, snapshot.PlayerId),
					RandomRolloutDatasetGenerator.ResultNameFor(game, snapshot.PlayerId), policies.Name, result);
		}

		private static void ApplyMulligan(Game game, Controller controller, IBotPolicy policy)
		{
			if (controller.Choice == null)
				return;

			game.Process(ChooseTask.Mulligan(controller, policy.Mulligan(game, controller)));
		}

		private static bool ProcessDecision(Game game, int playerId, BotTurnDecision decision, Action captureBeforeEndTurn, SelfPlayRolloutDatasetResult result)
		{
			IReadOnlyList<PlayerTask> tasks = decision.Tasks;
			if (tasks.Count == 0)
				tasks = game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).Take(1).ToList();

			foreach (PlayerTask task in tasks)
			{
				if (game.State != State.RUNNING || game.CurrentPlayer.Id != playerId)
					break;

				if (task is EndTurnTask)
					captureBeforeEndTurn?.Invoke();

				if (!game.Process(task))
					return false;

				result.ActionsPlayed++;
			}

			return true;
		}

		private static PlayerTask SelectedRootAction(BotTurnDecision decision, IReadOnlyList<PlayerTask> legalActions)
		{
			if (decision.Tasks.Count > 0)
				return decision.Tasks[0];
			return legalActions.FirstOrDefault();
		}

	}
}
