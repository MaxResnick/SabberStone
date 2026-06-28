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
using System.IO;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class FirebatNaxxTerminalViewerConfig
	{
		public long Seed { get; set; } = 1;
		public int MaxTurns { get; set; } = 80;
		public int MaxDecisions { get; set; } = 1000;
		public string Policy { get; set; } = "candidate";
		public string WeightsPath { get; set; }
		public string EvaluationPolicy { get; set; }
		public string EvaluationWeightsPath { get; set; }
		public bool ShowEvaluations { get; set; }
		public int EvaluationDecision { get; set; } = -1;
		public int MaxEvaluationFeatures { get; set; }
		public SearchConfig SearchConfig { get; set; } = new SearchConfig();
		public bool RenderAfterEachAction { get; set; }
	}

	public sealed class FirebatNaxxTerminalViewerResult
	{
		public PlayState DruidResult { get; set; }
		public PlayState ZooResult { get; set; }
		public int Turns { get; set; }
		public int Decisions { get; set; }
		public int Actions { get; set; }
		public int NodesVisited { get; set; }
		public TimeSpan SearchElapsed { get; set; }
		public bool HitDecisionCap { get; set; }
		public string Error { get; set; }
		public double AverageMoveMs => Decisions == 0 ? 0 : SearchElapsed.TotalMilliseconds / Decisions;
	}

	public static class FirebatNaxxTerminalViewer
	{
		public static FirebatNaxxTerminalViewerResult Show(FirebatNaxxTerminalViewerConfig config, TextWriter writer)
		{
			if (config == null)
				throw new ArgumentNullException(nameof(config));
			if (writer == null)
				throw new ArgumentNullException(nameof(writer));
			if (config.SearchConfig == null)
				config.SearchConfig = new SearchConfig();

			var result = new FirebatNaxxTerminalViewerResult
			{
				DruidResult = PlayState.INVALID,
				ZooResult = PlayState.INVALID
			};

			try
			{
				FirebatNaxxPolicySet policies = FirebatNaxxPolicyFactory.Create(config.Policy, config.WeightsPath, "viewer", config.Seed);
				FirebatNaxxPolicySet evaluationPolicies = CreateEvaluationPolicies(config);
				Game game = FirebatNaxxGameFactory.Create(config.Seed);
				game.StartGame();

				writer.WriteLine($"Firebat Naxx game viewer");
				writer.WriteLine($"seed={config.Seed}, policy={policies.Name}");
				writer.WriteLine($"druid={policies.Druid.Name}, zoo={policies.Zoo.Name}");
				if (config.ShowEvaluations || config.EvaluationDecision > 0)
					writer.WriteLine($"evalPolicy={evaluationPolicies.Name}");
				writer.WriteLine();

				PrintMulligan(game, game.Player1, policies.Druid, writer);
				PrintMulligan(game, game.Player2, policies.Zoo, writer);
				game.MainReady();

				Render(game, writer, "Initial state");

				while (game.State == State.RUNNING && game.Turn <= config.MaxTurns && result.Decisions < config.MaxDecisions)
				{
					Controller player = game.CurrentPlayer;
					IBotPolicy currentPolicy = player == game.Player1 ? policies.Druid : policies.Zoo;
					IBotPolicy opponentPolicy = player == game.Player1 ? policies.Zoo : policies.Druid;
					int currentPlayerId = player.Id;
					int decisionNumber = result.Decisions + 1;

					if (config.EvaluationDecision == decisionNumber)
					{
						Render(game, writer, $"Evaluation spot before decision {decisionNumber}");
						PrintEvaluations(game, evaluationPolicies, config.MaxEvaluationFeatures, writer);
						break;
					}

					writer.WriteLine();
					writer.WriteLine($"=== Turn {game.Turn}: {player.Name} ({currentPolicy.Name}) ===");
					if (config.ShowEvaluations)
						PrintEvaluations(game, evaluationPolicies, config.MaxEvaluationFeatures, writer);
					BotTurnDecision decision = currentPolicy.SelectTurn(game, player, new BotTurnContext(config.SearchConfig, opponentPolicy));
					result.Decisions++;
					result.NodesVisited += decision.NodesVisited;
					result.SearchElapsed += decision.Elapsed;
					writer.WriteLine($"decision score={decision.Score}, search={decision.SearchName}, nodes={decision.NodesVisited}, elapsedMs={decision.Elapsed.TotalMilliseconds:0.0}");

					if (!ProcessDecision(game, currentPlayerId, decision, config.RenderAfterEachAction, writer, result))
						break;

					if (!config.RenderAfterEachAction && game.State == State.RUNNING)
						Render(game, writer, "After decision");
				}

				result.HitDecisionCap = game.State == State.RUNNING && result.Decisions >= config.MaxDecisions;
				result.DruidResult = game.Player1.PlayState;
				result.ZooResult = game.Player2.PlayState;
				result.Turns = game.Turn;

				Render(game, writer, "Final state");
				writer.WriteLine();
				writer.WriteLine($"Result: {FirebatNaxxGameFactory.DruidName}={game.Player1.PlayState}, {FirebatNaxxGameFactory.WarlockName}={game.Player2.PlayState}, turns={game.Turn}, decisions={result.Decisions}, actions={result.Actions}, avgMoveMs={result.AverageMoveMs:0.0}, nodes={result.NodesVisited}");
				if (result.HitDecisionCap)
					writer.WriteLine($"Stopped after max decisions ({config.MaxDecisions}).");
			}
			catch (Exception ex)
			{
				result.Error = ex.GetType().Name + ": " + ex.Message;
				writer.WriteLine(result.Error);
			}

			return result;
		}

		private static void PrintMulligan(Game game, Controller controller, IBotPolicy policy, TextWriter writer)
		{
			if (controller.Choice == null)
				return;

			var choices = controller.Choice.Choices
				.Select(id => game.IdEntityDic[id])
				.OfType<IPlayable>()
				.ToList();
			var keepIds = policy.Mulligan(game, controller);
			string keep = String.Join(", ", choices.Where(card => keepIds.Contains(card.Id)).Select(CardName));
			string replace = String.Join(", ", choices.Where(card => !keepIds.Contains(card.Id)).Select(CardName));

			writer.WriteLine($"{controller.Name} opening hand: {String.Join(", ", choices.Select(CardName))}");
			writer.WriteLine($"{controller.Name} keep: {(String.IsNullOrEmpty(keep) ? "(none)" : keep)}");
			writer.WriteLine($"{controller.Name} mulligan: {(String.IsNullOrEmpty(replace) ? "(none)" : replace)}");
			game.Process(ChooseTask.Mulligan(controller, keepIds));
		}

		private static FirebatNaxxPolicySet CreateEvaluationPolicies(FirebatNaxxTerminalViewerConfig config)
		{
			string policy = String.IsNullOrWhiteSpace(config.EvaluationPolicy) ? config.Policy : config.EvaluationPolicy;
			string weights = String.IsNullOrWhiteSpace(config.EvaluationWeightsPath) ? config.WeightsPath : config.EvaluationWeightsPath;
			return FirebatNaxxPolicyFactory.Create(policy, weights, "eval", config.Seed);
		}

		private static void PrintEvaluations(Game game, FirebatNaxxPolicySet policies, int maxFeatures, TextWriter writer)
		{
			PrintEvaluation(game, game.Player1, policies.Druid.Evaluator, Math.Max(0, maxFeatures), writer);
			PrintEvaluation(game, game.Player2, policies.Zoo.Evaluator, Math.Max(0, maxFeatures), writer);
		}

		private static void PrintEvaluation(Game game, Controller controller, IEvaluator evaluator, int maxFeatures, TextWriter writer)
		{
			EvaluationResult eval = evaluator.Evaluate(game, controller.Id);
			writer.WriteLine($"eval {controller.Name}: {evaluator.Name}, score={eval.Score}, value={eval.Score / 100000.0:0.000}");
			foreach (var feature in eval.Features
				.Where(kvp => kvp.Value != 0)
				.OrderByDescending(kvp => Math.Abs(kvp.Value))
				.ThenBy(kvp => kvp.Key, StringComparer.Ordinal)
				.Take(maxFeatures))
			{
				writer.WriteLine($"  {feature.Key}: {feature.Value}");
			}
		}

		private static bool ProcessDecision(Game game, int playerId, BotTurnDecision decision, bool renderAfterEachAction, TextWriter writer, FirebatNaxxTerminalViewerResult result)
		{
			var tasks = decision.Tasks;
			if (tasks.Count == 0)
				tasks = game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).Take(1).ToList();

			int index = 1;
			foreach (PlayerTask task in tasks)
			{
				if (game.State != State.RUNNING || game.CurrentPlayer.Id != playerId)
					break;

				writer.WriteLine($"  {index}. {task.FullPrint()}");
				if (!game.Process(task))
				{
					writer.WriteLine("  action rejected by engine");
					return false;
				}

				result.Actions++;
				if (renderAfterEachAction)
					Render(game, writer, $"After action {index}");
				index++;
			}

			return true;
		}

		private static void Render(Game game, TextWriter writer, string title)
		{
			writer.WriteLine();
			writer.WriteLine($"--- {title} ---");
			writer.Write(SabberStoneCore.Visualizer.Visualizer.Visualize(game));
		}

		private static string CardName(IPlayable playable)
		{
			return playable?.Card?.Name ?? "(unknown)";
		}
	}
}
