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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Tasks.PlayerTasks;
using SabberStoneBasicAI.Bots;
using SabberStoneBasicAI.Meta;
using SabberStoneBasicAI.Nodes;
using SabberStoneBasicAI.Score;

namespace SabberStoneBasicAI
{
	internal class Program
	{
		private static readonly Random Rnd = new Random();

		private static void Main(string[] args)
		{
			if (args.Length > 0 && args[0].Equals("benchmark", StringComparison.OrdinalIgnoreCase))
			{
				RunBenchmarkCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("pv-benchmark", StringComparison.OrdinalIgnoreCase))
			{
				RunPolicyValueBenchmarkCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("pv-arena", StringComparison.OrdinalIgnoreCase))
			{
				RunPolicyValueArenaCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("tune", StringComparison.OrdinalIgnoreCase))
			{
				RunTuneCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("generate-random-rollouts", StringComparison.OrdinalIgnoreCase))
			{
				RunGenerateRandomRolloutsCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("generate-selfplay-rollouts", StringComparison.OrdinalIgnoreCase))
			{
				RunGenerateSelfPlayRolloutsCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("self-play-iteration", StringComparison.OrdinalIgnoreCase))
			{
				RunSelfPlayIterationCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("show-game", StringComparison.OrdinalIgnoreCase))
			{
				RunShowGameCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("play", StringComparison.OrdinalIgnoreCase))
			{
				RunPlayCommand(args.Skip(1).ToArray());
				return;
			}

			if (args.Length > 0 && args[0].Equals("pv-play", StringComparison.OrdinalIgnoreCase))
			{
				RunPolicyValuePlayCommand(args.Skip(1).ToArray());
				return;
			}

			RunLegacyMatchupCommand(args);
		}

		private static int ReadInt(string[] args, int index, int fallback)
		{
			return args.Length > index && int.TryParse(args[index], out int value) ? value : fallback;
		}

		private static void RunLegacyMatchupCommand(string[] args)
		{
			int games = ReadInt(args, 0, 10);
			int maxDepth = ReadInt(args, 1, 8);
			int maxWidth = ReadInt(args, 2, 80);
			bool verbose = HasFlag(args, "--verbose");

			Console.WriteLine("Firebat Naxx matchup: Combo Druid vs Zoo Warlock");
			Console.WriteLine($"games={games}, maxDepth={maxDepth}, maxWidth={maxWidth}");
			Console.WriteLine();

			FirebatNaxxMatchupRunner.Run(games, maxDepth, maxWidth, verbose: verbose);
		}

		private static void RunBenchmarkCommand(string[] args)
		{
			int games = ReadOption(args, "--games", 20);
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);

			Console.WriteLine("Firebat Naxx benchmark");
			Console.WriteLine($"games={games}, seed={seed}, {SearchConfigSummary(config)}");
			FirebatNaxxBenchmarkRunner.PrintReport(FirebatNaxxBenchmarkRunner.RunBenchmark(games, seed, config, maxTurns, HasFlag(args, "--verbose")));
		}

		private static void RunPolicyValueBenchmarkCommand(string[] args)
		{
			int games = ReadOption(args, "--games", 20);
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);
			string weights = ReadStringOption(args, "--weights", null);

			Console.WriteLine(weights == null ? "Firebat Naxx policy-value benchmark" : "Firebat Naxx trained policy-value benchmark");
			Console.WriteLine($"games={games}, seed={seed}, {SearchConfigSummary(config)}");
			if (weights != null)
				Console.WriteLine($"weights={weights}");
			FirebatNaxxBenchmarkRunner.PrintReport(weights == null
				? FirebatNaxxBenchmarkRunner.RunPolicyValueBenchmark(games, seed, config, maxTurns, HasFlag(args, "--verbose"))
					: FirebatNaxxBenchmarkRunner.RunTrainedPolicyValueBenchmark(weights, games, seed, config, maxTurns, HasFlag(args, "--verbose")));
		}

		private static void RunPolicyValueArenaCommand(string[] args)
		{
			int games = ReadOption(args, "--games", 20);
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);
			string candidate = ReadStringOption(args, "--candidate", null);
			string incumbent = ReadStringOption(args, "--incumbent", null);
			if (String.IsNullOrWhiteSpace(candidate) || String.IsNullOrWhiteSpace(incumbent))
				throw new ArgumentException("pv-arena requires --candidate and --incumbent weights paths.");

			Console.WriteLine("Firebat Naxx trained policy-value arena");
			Console.WriteLine($"games={games}, seed={seed}, candidate={candidate}, incumbent={incumbent}");
			Console.WriteLine(SearchConfigSummary(config));
			FirebatNaxxBenchmarkReport report = FirebatNaxxBenchmarkRunner.RunTrainedPolicyValueArena(candidate, incumbent, games, seed, config, maxTurns, HasFlag(args, "--verbose"));
			FirebatNaxxBenchmarkRunner.PrintReport(report);
			PrintArenaSummary(report, ReadDoubleOption(args, "--promotion-threshold", 0.55));
		}

		private static void RunTuneCommand(string[] args)
		{
			int games = ReadOption(args, "--games", 10);
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);

			Console.WriteLine("Firebat Naxx tuning");
			Console.WriteLine($"gamesPerPreset={games}, seed={seed}");
			Console.WriteLine(SearchConfigSummary(config));
			FirebatNaxxBenchmarkRunner.RunTuning(games, seed, config, maxTurns);
		}

		private static void RunPlayCommand(string[] args)
		{
			int games = ReadOption(args, "--games", ReadInt(args, 0, 10));
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);

			Console.WriteLine("Firebat Naxx candidate mirror");
			Console.WriteLine(SearchConfigSummary(config));
			FirebatNaxxBenchmarkRunner.PrintReport(new FirebatNaxxBenchmarkReport(new[]
			{
				FirebatNaxxBenchmarkRunner.RunCandidateMirror(games, seed, config, maxTurns, HasFlag(args, "--verbose"))
			}));
		}

		private static void RunPolicyValuePlayCommand(string[] args)
		{
			int games = ReadOption(args, "--games", ReadInt(args, 0, 10));
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			SearchConfig config = ReadSearchConfig(args);
			string weights = ReadStringOption(args, "--weights", null);

			Console.WriteLine(weights == null ? "Firebat Naxx policy-value mirror" : "Firebat Naxx trained policy-value mirror");
			Console.WriteLine(SearchConfigSummary(config));
			if (weights != null)
				Console.WriteLine($"weights={weights}");
			FirebatNaxxBenchmarkRunner.PrintReport(new FirebatNaxxBenchmarkReport(new[]
			{
				weights == null
					? FirebatNaxxBenchmarkRunner.RunPolicyValueMirror(games, seed, config, maxTurns, HasFlag(args, "--verbose"))
					: FirebatNaxxBenchmarkRunner.RunTrainedPolicyValueMirror(weights, games, seed, config, maxTurns, HasFlag(args, "--verbose"))
			}));
		}

		private static void RunGenerateRandomRolloutsCommand(string[] args)
		{
			var config = new RandomRolloutDatasetConfig
			{
				Games = ReadOption(args, "--games", 100),
				Seed = ReadLongOption(args, "--seed", 1),
				MaxTurns = ReadOption(args, "--max-turns", 80),
				MaxActionsPerTurn = ReadOption(args, "--max-actions-per-turn", 80),
				OutputPath = ReadStringOption(args, "--output", "firebat-naxx-random-rollouts.jsonl"),
				RecordTurnEndSnapshots = !HasFlag(args, "--turn-start-only")
			};

			Console.WriteLine("Firebat Naxx random rollout dataset");
			Console.WriteLine($"games={config.Games}, seed={config.Seed}, maxTurns={config.MaxTurns}, maxActionsPerTurn={config.MaxActionsPerTurn}");
			Console.WriteLine($"output={config.OutputPath}");

			RandomRolloutDatasetResult result = RandomRolloutDatasetGenerator.Generate(config);
			Console.WriteLine($"completed={result.CompletedGames}, unfinished={result.UnfinishedGames}, errors={result.Errors}, cappedTurns={result.CappedTurns}");
			Console.WriteLine($"snapshots={result.Snapshots}, rows={result.RowsWritten}, legalValueRows={result.LegalValueRows}, fullInfoValueRows={result.FullInfoValueRows}, hiddenStateRows={result.HiddenStateRows}, policyRows={result.PolicyRows}");
			Console.WriteLine($"wrote {result.OutputPath}");
		}

		private static void RunGenerateSelfPlayRolloutsCommand(string[] args)
		{
			var config = new SelfPlayRolloutDatasetConfig
			{
				Games = ReadOption(args, "--games", 100),
				Seed = ReadLongOption(args, "--seed", 1),
				MaxTurns = ReadOption(args, "--max-turns", 80),
				MaxDecisions = ReadOption(args, "--max-decisions", 1000),
				OutputPath = ReadStringOption(args, "--output", "firebat-naxx-selfplay-rollouts.jsonl"),
				RecordTurnEndSnapshots = !HasFlag(args, "--turn-start-only"),
				Policy = ReadStringOption(args, "--policy", "baseline"),
				WeightsPath = ReadStringOption(args, "--weights", null),
				SearchConfig = ReadSearchConfig(args)
			};
			if (HasFlag(args, "--progress"))
			{
				config.ProgressIntervalGames = ReadOption(args, "--progress-every", 1);
				config.Progress = PrintSelfPlayProgress;
			}

			Console.WriteLine("Firebat Naxx self-play rollout dataset");
			Console.WriteLine($"games={config.Games}, seed={config.Seed}, policy={config.Policy}, maxTurns={config.MaxTurns}, maxDecisions={config.MaxDecisions}");
			Console.WriteLine(SearchConfigSummary(config.SearchConfig));
			if (config.WeightsPath != null)
				Console.WriteLine($"weights={config.WeightsPath}");
			Console.WriteLine($"output={config.OutputPath}");

			SelfPlayRolloutDatasetResult result = SelfPlayRolloutDatasetGenerator.Generate(config);
			Console.WriteLine($"completed={result.CompletedGames}, unfinished={result.UnfinishedGames}, errors={result.Errors}, decisionCappedGames={result.DecisionCappedGames}");
			Console.WriteLine($"decisions={result.Decisions}, actions={result.ActionsPlayed}, avgMoveMs={result.AverageMoveMs:0.0}, nodes={result.NodesVisited}");
			Console.WriteLine($"snapshots={result.Snapshots}, rows={result.RowsWritten}, legalValueRows={result.LegalValueRows}, fullInfoValueRows={result.FullInfoValueRows}, hiddenStateRows={result.HiddenStateRows}, policyRows={result.PolicyRows}");
			Console.WriteLine($"policy={result.PolicyName}");
			Console.WriteLine($"wrote {result.OutputPath}");
		}

		private static void RunSelfPlayIterationCommand(string[] args)
		{
			int iteration = ReadOption(args, "--iteration", 1);
			string root = Path.GetFullPath(ReadStringOption(args, "--output-dir", Path.Combine("data", "iterations")));
			string iterationName = $"iter-{Math.Max(1, iteration):000}";
			string iterationDir = Path.Combine(root, iterationName);
			string championPath = Path.Combine(root, "champion.json");
			Directory.CreateDirectory(iterationDir);

			string inputWeights = ReadStringOption(args, "--weights", null);
			if (String.IsNullOrWhiteSpace(inputWeights) && File.Exists(championPath))
			{
				inputWeights = championPath;
			}
			else if (String.IsNullOrWhiteSpace(inputWeights) && iteration > 1)
			{
				string previousWeights = Path.Combine(root, $"iter-{iteration - 1:000}", "weights.json");
				if (File.Exists(previousWeights))
					inputWeights = previousWeights;
			}

			string policy = ReadStringOption(args, "--policy", String.IsNullOrWhiteSpace(inputWeights) ? "random" : "trained-pv");
			string rolloutPath = Path.Combine(iterationDir, "selfplay.jsonl");
			string outputWeights = Path.Combine(iterationDir, "weights.json");
			int games = ReadOption(args, "--games", 100);
			long seed = ReadLongOption(args, "--seed", 1);
			int maxTurns = ReadOption(args, "--max-turns", 80);
			int maxDecisions = ReadOption(args, "--max-decisions", 1000);
			SearchConfig searchConfig = ReadSearchConfig(args);

			Console.WriteLine("Firebat Naxx self-play iteration");
			Console.WriteLine($"iteration={iterationName}, outputDir={iterationDir}");
			Console.WriteLine($"champion={championPath}");
			Console.WriteLine($"selfPlayPolicy={policy}, games={games}, seed={seed}");
			Console.WriteLine(SearchConfigSummary(searchConfig));
			if (!String.IsNullOrWhiteSpace(inputWeights))
				Console.WriteLine($"inputWeights={inputWeights}");

			var rolloutConfig = new SelfPlayRolloutDatasetConfig
			{
				Games = games,
				Seed = seed,
				MaxTurns = maxTurns,
				MaxDecisions = maxDecisions,
				OutputPath = rolloutPath,
				RecordTurnEndSnapshots = !HasFlag(args, "--turn-start-only"),
				Policy = policy,
				WeightsPath = inputWeights,
				SearchConfig = searchConfig
			};
			if (HasFlag(args, "--progress"))
			{
				rolloutConfig.ProgressIntervalGames = ReadOption(args, "--progress-every", 1);
				rolloutConfig.Progress = PrintSelfPlayProgress;
			}

			SelfPlayRolloutDatasetResult rollout = SelfPlayRolloutDatasetGenerator.Generate(rolloutConfig);
			Console.WriteLine($"rollouts completed={rollout.CompletedGames}, unfinished={rollout.UnfinishedGames}, errors={rollout.Errors}, decisionCappedGames={rollout.DecisionCappedGames}");
			Console.WriteLine($"rolloutRows={rollout.RowsWritten}, valueRows={rollout.LegalValueRows + rollout.FullInfoValueRows}, hiddenRows={rollout.HiddenStateRows}, policyRows={rollout.PolicyRows}");
			Console.WriteLine($"rolloutFile={rollout.OutputPath}");

			RunTrainer(args, rolloutPath, outputWeights);

			int benchmarkGames = ReadOption(args, "--benchmark-games", 10);
			long validationSeed = ReadLongOption(args, "--validation-seed", seed + 100000);
			Console.WriteLine();
			Console.WriteLine($"Validation benchmark: trained weights vs baseline, games={benchmarkGames}, seed={validationSeed}");
			Console.WriteLine($"weights={outputWeights}");
			FirebatNaxxBenchmarkRunner.PrintReport(FirebatNaxxBenchmarkRunner.RunTrainedPolicyValueBenchmark(outputWeights, benchmarkGames, validationSeed, searchConfig, maxTurns, HasFlag(args, "--verbose")));

			if (String.IsNullOrWhiteSpace(inputWeights))
			{
				CopyIfDifferent(outputWeights, championPath);
				Console.WriteLine();
				Console.WriteLine($"No incumbent weights. Promoted {outputWeights} to champion.");
				return;
			}

			int arenaGames = ReadOption(args, "--arena-games", benchmarkGames);
			double promotionThreshold = ReadDoubleOption(args, "--promotion-threshold", 0.55);
			long arenaSeed = ReadLongOption(args, "--arena-seed", validationSeed + 500000);
			Console.WriteLine();
			Console.WriteLine($"Arena gate: candidate vs incumbent, games={arenaGames}, seed={arenaSeed}, threshold={promotionThreshold:0.000}");
			FirebatNaxxBenchmarkReport arena = FirebatNaxxBenchmarkRunner.RunTrainedPolicyValueArena(outputWeights, inputWeights, arenaGames, arenaSeed, searchConfig, maxTurns, HasFlag(args, "--verbose"));
			FirebatNaxxBenchmarkRunner.PrintReport(arena);
			bool promoted = PrintArenaSummary(arena, promotionThreshold);
			CopyIfDifferent(promoted ? outputWeights : inputWeights, championPath);
			Console.WriteLine(promoted
				? $"Promoted candidate to champion: {championPath}"
				: $"Kept incumbent champion: {championPath}");
		}

		private static void RunTrainer(string[] args, string rolloutPath, string outputWeights)
		{
			string python = ReadStringOption(args, "--python", "python3");
			var startInfo = new ProcessStartInfo
			{
				FileName = python,
				WorkingDirectory = Environment.CurrentDirectory,
				UseShellExecute = false
			};
			startInfo.ArgumentList.Add(Path.Combine("tools", "train_firebat_value.py"));
			startInfo.ArgumentList.Add(rolloutPath);
			startInfo.ArgumentList.Add("--output");
			startInfo.ArgumentList.Add(outputWeights);
			startInfo.ArgumentList.Add("--epochs");
			startInfo.ArgumentList.Add(ReadOption(args, "--epochs", 30).ToString());
			startInfo.ArgumentList.Add("--learning-rate");
			startInfo.ArgumentList.Add(ReadDoubleOption(args, "--learning-rate", 0.03).ToString(System.Globalization.CultureInfo.InvariantCulture));
			startInfo.ArgumentList.Add("--policy-epochs");
			startInfo.ArgumentList.Add(ReadOption(args, "--policy-epochs", ReadOption(args, "--epochs", 30)).ToString());
			startInfo.ArgumentList.Add("--policy-learning-rate");
			startInfo.ArgumentList.Add(ReadDoubleOption(args, "--policy-learning-rate", ReadDoubleOption(args, "--learning-rate", 0.03)).ToString(System.Globalization.CultureInfo.InvariantCulture));
			startInfo.ArgumentList.Add("--l2");
			startInfo.ArgumentList.Add(ReadDoubleOption(args, "--l2", 0.0001).ToString(System.Globalization.CultureInfo.InvariantCulture));
			startInfo.ArgumentList.Add("--holdout-mod");
			startInfo.ArgumentList.Add(ReadOption(args, "--holdout-mod", 5).ToString());
			startInfo.ArgumentList.Add("--seed");
			startInfo.ArgumentList.Add(ReadOption(args, "--train-seed", 1).ToString());

			Console.WriteLine();
			Console.WriteLine("Training policy/value model");
			using (Process process = Process.Start(startInfo))
			{
				process.WaitForExit();
				if (process.ExitCode != 0)
					throw new InvalidOperationException($"Trainer failed with exit code {process.ExitCode}.");
			}
		}

		private static void PrintSelfPlayProgress(SelfPlayRolloutProgress progress)
		{
			SelfPlayRolloutDatasetResult result = progress.Result;
			Console.WriteLine(
				$"progress phase=selfplay games={progress.GamesProcessed}/{progress.Games} completed={result.CompletedGames} unfinished={result.UnfinishedGames} errors={result.Errors} decisionCapped={result.DecisionCappedGames} decisions={result.Decisions} actions={result.ActionsPlayed} policyRows={result.PolicyRows} rows={result.RowsWritten} nodes={result.NodesVisited} avgMoveMs={result.AverageMoveMs:0.0} elapsedSec={progress.Elapsed.TotalSeconds:0.0} lastSeed={progress.LastGameSeed}");
			Console.Out.Flush();
		}

		private static bool PrintArenaSummary(FirebatNaxxBenchmarkReport report, double promotionThreshold)
		{
			int wins = FirebatNaxxBenchmarkRunner.CandidateArenaWins(report);
			int games = FirebatNaxxBenchmarkRunner.CandidateArenaGames(report);
			double rate = games == 0 ? 0 : wins / (double)games;
			bool promoted = games > 0 && rate >= promotionThreshold;
			Console.WriteLine();
			Console.WriteLine($"Arena candidate aggregate: {wins}/{games} wins ({rate * 100:0.0}%), threshold={promotionThreshold * 100:0.0}%, promote={(promoted ? "yes" : "no")}.");
			return promoted;
		}

		private static void CopyIfDifferent(string source, string destination)
		{
			string fullSource = Path.GetFullPath(source);
			string fullDestination = Path.GetFullPath(destination);
			if (fullSource.Equals(fullDestination, StringComparison.OrdinalIgnoreCase))
				return;
			Directory.CreateDirectory(Path.GetDirectoryName(fullDestination));
			File.Copy(fullSource, fullDestination, overwrite: true);
		}

		private static void RunShowGameCommand(string[] args)
		{
			Console.OutputEncoding = Encoding.UTF8;
			var config = new FirebatNaxxTerminalViewerConfig
			{
				Seed = ReadLongOption(args, "--seed", 1),
				MaxTurns = ReadOption(args, "--max-turns", 80),
				MaxDecisions = ReadOption(args, "--max-decisions", 1000),
				Policy = ReadStringOption(args, "--policy", "candidate"),
				WeightsPath = ReadStringOption(args, "--weights", null),
				EvaluationPolicy = ReadStringOption(args, "--eval-policy", null),
				EvaluationWeightsPath = ReadStringOption(args, "--eval-weights", null),
				ShowEvaluations = HasFlag(args, "--eval") || HasFlag(args, "--show-eval"),
				EvaluationDecision = ReadOption(args, "--eval-decision", -1),
				MaxEvaluationFeatures = ReadOption(args, "--eval-features", 0),
				RenderAfterEachAction = HasFlag(args, "--step"),
				SearchConfig = ReadSearchConfig(args)
			};

			FirebatNaxxTerminalViewer.Show(config, Console.Out);
		}

		private static SearchConfig ReadSearchConfig(string[] args)
		{
			return new SearchConfig
			{
				MaxDepth = ReadOption(args, "--depth", 8),
				MaxWidth = ReadOption(args, "--width", 80),
				CandidateLines = ReadOption(args, "--lines", 12),
				OpponentDepth = ReadOption(args, "--opponent-depth", 6),
				OpponentResponseLines = ReadOption(args, "--opponent-lines", 8),
				TimeBudgetMs = ReadOption(args, "--time-ms", 2000),
				MctsIterations = ReadOption(args, "--mcts-sims", 160),
				MctsExploration = ReadDoubleOption(args, "--mcts-cpuct", 1.5)
			};
		}

		private static string SearchConfigSummary(SearchConfig config)
		{
			return $"depth={config.MaxDepth}, width={config.MaxWidth}, candidateLines={config.CandidateLines}, opponentDepth={config.OpponentDepth}, timeMs={config.TimeBudgetMs}, mctsSims={config.MctsIterations}, mctsCpuct={config.MctsExploration:0.###}";
		}

		private static int ReadOption(string[] args, string name, int fallback)
		{
			for (int i = 0; i < args.Length - 1; i++)
			{
				if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int value))
					return value;
			}
			return fallback;
		}

		private static long ReadLongOption(string[] args, string name, long fallback)
		{
			for (int i = 0; i < args.Length - 1; i++)
			{
				if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && long.TryParse(args[i + 1], out long value))
					return value;
			}
			return fallback;
		}

		private static string ReadStringOption(string[] args, string name, string fallback)
		{
			for (int i = 0; i < args.Length - 1; i++)
			{
				if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
					return args[i + 1];
			}
			return fallback;
		}

		private static double ReadDoubleOption(string[] args, string name, double fallback)
		{
			for (int i = 0; i < args.Length - 1; i++)
			{
				if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value))
					return value;
			}
			return fallback;
		}

		private static bool HasFlag(string[] args, string name)
		{
			return args.Any(arg => arg.Equals(name, StringComparison.OrdinalIgnoreCase));
		}

		public static void RandomGames()
		{
			int total = 10000;
			var watch = Stopwatch.StartNew();

			var gameConfig = new GameConfig()
			{
				StartPlayer = -1,
				Player1Name = "FitzVonGerald",
				Player1HeroClass = CardClass.PALADIN,
				Player1Deck = new List<Card>()
						{
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Knight"),
						Cards.FromName("Stormwind Knight")
						},
				Player2Name = "RehHausZuckFuchs",
				Player2HeroClass = CardClass.PALADIN,
				Player2Deck = new List<Card>()
						{
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Knight"),
						Cards.FromName("Stormwind Knight")
						},
				FillDecks = false,
				Shuffle = true,
				SkipMulligan = false,
				Logging = false,
				History = false
			};

			int turns = 0;
			int[] wins = new[] { 0, 0 };
			for (int i = 0; i < total; i++)
			{
				var game = new Game(gameConfig);
				game.StartGame();

				game.Process(ChooseTask.Mulligan(game.Player1, new List<int>()));
				game.Process(ChooseTask.Mulligan(game.Player2, new List<int>()));

				game.MainReady();

				while (game.State != State.COMPLETE)
				{
					List<PlayerTask> options = game.CurrentPlayer.Options();
					PlayerTask option = options[Rnd.Next(options.Count)];
					//Console.WriteLine(option.FullPrint());
					game.Process(option);


				}
				turns += game.Turn;
				if (game.Player1.PlayState == PlayState.WON)
					wins[0]++;
				if (game.Player2.PlayState == PlayState.WON)
					wins[1]++;

			}
			watch.Stop();

			Console.WriteLine($"{total} games with {turns} turns took {watch.ElapsedMilliseconds} ms => " +
							  $"Avg. {watch.ElapsedMilliseconds / total} per game " +
							  $"and {watch.ElapsedMilliseconds / (total * turns)} per turn!");
			Console.WriteLine($"playerA {wins[0] * 100 / total}% vs. playerB {wins[1] * 100 / total}%!");
		}

		public static void OneTurn()
		{
			var game = new Game(
				new GameConfig()
				{
					StartPlayer = 1,
					Player1Name = "FitzVonGerald",
					Player1HeroClass = CardClass.WARRIOR,
					Player1Deck = Decks.AggroPirateWarrior,
					Player2Name = "RehHausZuckFuchs",
					Player2HeroClass = CardClass.SHAMAN,
					Player2Deck = Decks.MidrangeJadeShaman,
					FillDecks = false,
					Shuffle = false,
					SkipMulligan = false
				});
			game.Player1.BaseMana = 10;
			game.StartGame();

			var aiPlayer1 = new AggroScore();
			var aiPlayer2 = new AggroScore();

			game.Process(ChooseTask.Mulligan(game.Player1, aiPlayer1.MulliganRule().Invoke(game.Player1.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList())));
			game.Process(ChooseTask.Mulligan(game.Player2, aiPlayer2.MulliganRule().Invoke(game.Player2.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList())));

			game.MainReady();

			while (game.CurrentPlayer == game.Player1)
			{
				Console.WriteLine($"* Calculating solutions *** Player 1 ***");

				List<OptionNode> solutions = OptionNode.GetSolutions(game, game.Player1.Id, aiPlayer1, 10, 500);

				var solution = new List<PlayerTask>();
				solutions.OrderByDescending(p => p.Score).First().PlayerTasks(ref solution);
				Console.WriteLine($"- Player 1 - <{game.CurrentPlayer.Name}> ---------------------------");

				foreach (PlayerTask task in solution)
				{
					Console.WriteLine(task.FullPrint());
					game.Process(task);
					if (game.CurrentPlayer.Choice != null)
						break;
				}
			}

			Console.WriteLine(game.Player1.HandZone.FullPrint());
			Console.WriteLine(game.Player1.BoardZone.FullPrint());
		}

		public static void FullGame()
		{
			var game = new Game(
				new GameConfig()
				{
					StartPlayer = 1,
					Player1Name = "FitzVonGerald",
					Player1HeroClass = CardClass.WARRIOR,
					Player1Deck = Decks.AggroPirateWarrior,
					Player2Name = "RehHausZuckFuchs",
					Player2HeroClass = CardClass.WARRIOR,
					Player2Deck = Decks.AggroPirateWarrior,
					FillDecks = false,
					Shuffle = true,
					SkipMulligan = false
				});
			game.StartGame();

			var aiPlayer1 = new AggroScore();
			var aiPlayer2 = new AggroScore();

			List<int> mulligan1 = aiPlayer1.MulliganRule().Invoke(game.Player1.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList());
			List<int> mulligan2 = aiPlayer2.MulliganRule().Invoke(game.Player2.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList());

			Console.WriteLine($"Player1: Mulligan {String.Join(",", mulligan1)}");
			Console.WriteLine($"Player2: Mulligan {String.Join(",", mulligan2)}");

			game.Process(ChooseTask.Mulligan(game.Player1, mulligan1));
			game.Process(ChooseTask.Mulligan(game.Player2, mulligan2));

			game.MainReady();

			while (game.State != State.COMPLETE)
			{
				Console.WriteLine("");
				Console.WriteLine($"Player1: {game.Player1.PlayState} / Player2: {game.Player2.PlayState} - " +
								  $"ROUND {(game.Turn + 1) / 2} - {game.CurrentPlayer.Name}");
				Console.WriteLine($"Hero[P1]: {game.Player1.Hero.Health} / Hero[P2]: {game.Player2.Hero.Health}");
				Console.WriteLine("");
				while (game.State == State.RUNNING && game.CurrentPlayer == game.Player1)
				{
					Console.WriteLine($"* Calculating solutions *** Player 1 ***");
					List<OptionNode> solutions = OptionNode.GetSolutions(game, game.Player1.Id, aiPlayer1, 10, 500);
					var solution = new List<PlayerTask>();
					solutions.OrderByDescending(p => p.Score).First().PlayerTasks(ref solution);
					Console.WriteLine($"- Player 1 - <{game.CurrentPlayer.Name}> ---------------------------");
					foreach (PlayerTask task in solution)
					{
						Console.WriteLine(task.FullPrint());
						game.Process(task);
						if (game.CurrentPlayer.Choice != null)
						{
							Console.WriteLine($"* Recaclulating due to a final solution ...");
							break;
						}
					}
				}

				// Random mode for Player 2
				Console.WriteLine($"- Player 2 - <{game.CurrentPlayer.Name}> ---------------------------");
				while (game.State == State.RUNNING && game.CurrentPlayer == game.Player2)
				{
					//var options = game.Options(game.CurrentPlayer);
					//var option = options[Rnd.Next(options.Count)];
					//Log.Info($"[{option.FullPrint()}]");
					//game.Process(option);
					Console.WriteLine($"* Calculating solutions *** Player 2 ***");
					List<OptionNode> solutions = OptionNode.GetSolutions(game, game.Player2.Id, aiPlayer2, 10, 500);
					var solution = new List<PlayerTask>();
					solutions.OrderByDescending(p => p.Score).First().PlayerTasks(ref solution);
					Console.WriteLine($"- Player 2 - <{game.CurrentPlayer.Name}> ---------------------------");
					foreach (PlayerTask task in solution)
					{
						Console.WriteLine(task.FullPrint());
						game.Process(task);
						if (game.CurrentPlayer.Choice != null)
						{
							Console.WriteLine($"* Recaclulating due to a final solution ...");
							break;
						}
					}
				}
			}
			Console.WriteLine($"Game: {game.State}, Player1: {game.Player1.PlayState} / Player2: {game.Player2.PlayState}");
		}

		public static void TestFullGames()
		{

			int maxGames = 1000;
			int maxDepth = 10;
			int maxWidth = 14;
			int[] player1Stats = new int[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 };
			int[] player2Stats = new int[] { 0, 0, 0, 0, 0, 0, 0, 0, 0 };

			var gameConfig = new GameConfig()
			{
				StartPlayer = -1,
				Player1Name = "FitzVonGerald",
				Player1HeroClass = CardClass.PALADIN,
				Player1Deck = new List<Card>()
						{
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Knight"),
						Cards.FromName("Stormwind Knight")
						},
				Player2Name = "RehHausZuckFuchs",
				Player2HeroClass = CardClass.PALADIN,
				Player2Deck = new List<Card>()
						{
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Blessing of Might"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Gnomish Inventor"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Goldshire Footman"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hammer of Wrath"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Hand of Protection"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Holy Light"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Ironforge Rifleman"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Light's Justice"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Lord of the Arena"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Nightblade"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Raid Leader"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stonetusk Boar"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormpike Commando"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Champion"),
						Cards.FromName("Stormwind Knight"),
						Cards.FromName("Stormwind Knight")
						},
				FillDecks = false,
				Shuffle = true,
				SkipMulligan = false,
				Logging = false,
				History = false
			};

			for (int i = 0; i < maxGames; i++)
			{
				var game = new Game(gameConfig);
				game.StartGame();

				var aiPlayer1 = new AggroScore();
				var aiPlayer2 = new AggroScore();

				List<int> mulligan1 = aiPlayer1.MulliganRule().Invoke(game.Player1.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList());
				List<int> mulligan2 = aiPlayer2.MulliganRule().Invoke(game.Player2.Choice.Choices.Select(p => game.IdEntityDic[p]).ToList());

				game.Process(ChooseTask.Mulligan(game.Player1, mulligan1));
				game.Process(ChooseTask.Mulligan(game.Player2, mulligan2));

				game.MainReady();

				while (game.State != State.COMPLETE)
				{
					while (game.State == State.RUNNING && game.CurrentPlayer == game.Player1)
					{
						List<OptionNode> solutions = OptionNode.GetSolutions(game, game.Player1.Id, aiPlayer1, maxDepth, maxWidth);
						var solution = new List<PlayerTask>();
						solutions.OrderByDescending(p => p.Score).First().PlayerTasks(ref solution);
						foreach (PlayerTask task in solution)
						{
							game.Process(task);
							if (game.CurrentPlayer.Choice != null)
								break;
						}
					}
					while (game.State == State.RUNNING && game.CurrentPlayer == game.Player2)
					{
						List<OptionNode> solutions = OptionNode.GetSolutions(game, game.Player2.Id, aiPlayer2, maxDepth, maxWidth);
						var solution = new List<PlayerTask>();
						solutions.OrderByDescending(p => p.Score).First().PlayerTasks(ref solution);
						foreach (PlayerTask task in solution)
						{
							game.Process(task);
							if (game.CurrentPlayer.Choice != null)
								break;
						}
					}
				}

				player1Stats[(int)game.Player1.PlayState]++;
				player2Stats[(int)game.Player2.PlayState]++;

				Console.WriteLine($"{i}.Game: {game.State}, Player1: {game.Player1.PlayState} / Player2: {game.Player2.PlayState}");
			}

			Console.WriteLine($"Player1: {String.Join(",", player1Stats)}");
			Console.WriteLine($"Player2: {String.Join(",", player2Stats)}");
		}

	}
}
