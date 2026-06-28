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
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class FirebatNaxxGameResult
	{
		public int Seed { get; set; }
		public string Player1Policy { get; set; }
		public string Player2Policy { get; set; }
		public PlayState Player1Result { get; set; }
		public PlayState Player2Result { get; set; }
		public int Turns { get; set; }
		public int Decisions { get; set; }
		public int NodesVisited { get; set; }
		public TimeSpan SearchElapsed { get; set; }
		public string Error { get; set; }
		public bool IsComplete => Error == null && Player1Result != PlayState.INVALID && Player2Result != PlayState.INVALID;
	}

	public sealed class FirebatNaxxScenarioResult
	{
		private readonly List<FirebatNaxxGameResult> _games = new List<FirebatNaxxGameResult>();

		public FirebatNaxxScenarioResult(string name, string player1Policy, string player2Policy)
		{
			Name = name;
			Player1Policy = player1Policy;
			Player2Policy = player2Policy;
		}

		public string Name { get; }
		public string Player1Policy { get; }
		public string Player2Policy { get; }
		public IReadOnlyList<FirebatNaxxGameResult> Games => _games;
		public int Player1Wins => _games.Count(game => game.Player1Result == PlayState.WON);
		public int Player2Wins => _games.Count(game => game.Player2Result == PlayState.WON);
		public int Ties => _games.Count(game => game.Player1Result == PlayState.TIED || game.Player2Result == PlayState.TIED);
		public int Unfinished => _games.Count(game => game.Error == null && game.Player1Result != PlayState.WON && game.Player2Result != PlayState.WON && game.Player1Result != PlayState.TIED && game.Player2Result != PlayState.TIED);
		public int Errors => _games.Count(game => game.Error != null);
		public double AverageTurns => _games.Count == 0 ? 0 : _games.Average(game => game.Turns);
		public double AverageMoveMs => _games.Sum(game => game.Decisions) == 0 ? 0 : _games.Sum(game => game.SearchElapsed.TotalMilliseconds) / _games.Sum(game => game.Decisions);
		public int NodesVisited => _games.Sum(game => game.NodesVisited);

		public void Add(FirebatNaxxGameResult result)
		{
			_games.Add(result);
		}
	}

	public sealed class FirebatNaxxBenchmarkReport
	{
		public FirebatNaxxBenchmarkReport(IReadOnlyList<FirebatNaxxScenarioResult> scenarios)
		{
			Scenarios = scenarios;
		}

		public IReadOnlyList<FirebatNaxxScenarioResult> Scenarios { get; }
	}

	public static class FirebatNaxxBenchmarkRunner
	{
		public static FirebatNaxxBenchmarkReport RunBenchmark(int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			var scenarios = new List<FirebatNaxxScenarioResult>
			{
				RunScenario("baseline mirror", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.BaselineZoo(), games, seed, config, maxTurns, verbose),
				RunScenario("candidate druid vs baseline zoo", FirebatNaxxPolicies.CandidateDruid(), FirebatNaxxPolicies.BaselineZoo(), games, seed + 1000, config, maxTurns, verbose),
				RunScenario("baseline druid vs candidate zoo", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.CandidateZoo(), games, seed + 2000, config, maxTurns, verbose),
				RunScenario("candidate mirror", FirebatNaxxPolicies.CandidateDruid(), FirebatNaxxPolicies.CandidateZoo(), games, seed + 3000, config, maxTurns, verbose)
			};

			return new FirebatNaxxBenchmarkReport(scenarios);
		}

		public static FirebatNaxxBenchmarkReport RunPolicyValueBenchmark(int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			var scenarios = new List<FirebatNaxxScenarioResult>
			{
				RunScenario("baseline mirror", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.BaselineZoo(), games, seed, config, maxTurns, verbose),
				RunScenario("policy-value druid vs baseline zoo", FirebatNaxxPolicies.PolicyValueDruid(), FirebatNaxxPolicies.BaselineZoo(), games, seed + 1000, config, maxTurns, verbose),
				RunScenario("baseline druid vs policy-value zoo", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.PolicyValueZoo(), games, seed + 2000, config, maxTurns, verbose),
				RunScenario("policy-value mirror", FirebatNaxxPolicies.PolicyValueDruid(), FirebatNaxxPolicies.PolicyValueZoo(), games, seed + 3000, config, maxTurns, verbose)
			};

			return new FirebatNaxxBenchmarkReport(scenarios);
		}

		public static FirebatNaxxBenchmarkReport RunTrainedPolicyValueBenchmark(string modelPath, int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			var scenarios = new List<FirebatNaxxScenarioResult>
			{
				RunScenario("baseline mirror", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.BaselineZoo(), games, seed, config, maxTurns, verbose),
				RunScenario("trained policy-value druid vs baseline zoo", FirebatNaxxPolicies.TrainedPolicyValueDruid(modelPath), FirebatNaxxPolicies.BaselineZoo(), games, seed + 1000, config, maxTurns, verbose),
				RunScenario("baseline druid vs trained policy-value zoo", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.TrainedPolicyValueZoo(modelPath), games, seed + 2000, config, maxTurns, verbose),
				RunScenario("trained policy-value mirror", FirebatNaxxPolicies.TrainedPolicyValueDruid(modelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(modelPath), games, seed + 3000, config, maxTurns, verbose)
			};

			return new FirebatNaxxBenchmarkReport(scenarios);
		}

		public static FirebatNaxxBenchmarkReport RunTrainedPolicyValueArena(string candidateModelPath, string incumbentModelPath, int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			var scenarios = new List<FirebatNaxxScenarioResult>
			{
				RunScenario("candidate druid vs incumbent zoo", FirebatNaxxPolicies.TrainedPolicyValueDruid(candidateModelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(incumbentModelPath), games, seed, config, maxTurns, verbose),
				RunScenario("incumbent druid vs candidate zoo", FirebatNaxxPolicies.TrainedPolicyValueDruid(incumbentModelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(candidateModelPath), games, seed + 1000, config, maxTurns, verbose),
				RunScenario("candidate mirror", FirebatNaxxPolicies.TrainedPolicyValueDruid(candidateModelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(candidateModelPath), games, seed + 2000, config, maxTurns, verbose),
				RunScenario("incumbent mirror", FirebatNaxxPolicies.TrainedPolicyValueDruid(incumbentModelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(incumbentModelPath), games, seed + 3000, config, maxTurns, verbose)
			};

			return new FirebatNaxxBenchmarkReport(scenarios);
		}

		public static int CandidateArenaWins(FirebatNaxxBenchmarkReport report)
		{
			FirebatNaxxScenarioResult candidateDruid = report.Scenarios.FirstOrDefault(s => s.Name == "candidate druid vs incumbent zoo");
			FirebatNaxxScenarioResult candidateZoo = report.Scenarios.FirstOrDefault(s => s.Name == "incumbent druid vs candidate zoo");
			return (candidateDruid?.Player1Wins ?? 0) + (candidateZoo?.Player2Wins ?? 0);
		}

		public static int CandidateArenaGames(FirebatNaxxBenchmarkReport report)
		{
			FirebatNaxxScenarioResult candidateDruid = report.Scenarios.FirstOrDefault(s => s.Name == "candidate druid vs incumbent zoo");
			FirebatNaxxScenarioResult candidateZoo = report.Scenarios.FirstOrDefault(s => s.Name == "incumbent druid vs candidate zoo");
			return (candidateDruid?.Games.Count ?? 0) + (candidateZoo?.Games.Count ?? 0);
		}

		public static FirebatNaxxScenarioResult RunCandidateMirror(int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			return RunScenario("candidate mirror", FirebatNaxxPolicies.CandidateDruid(), FirebatNaxxPolicies.CandidateZoo(), games, seed, config, maxTurns, verbose);
		}

		public static FirebatNaxxScenarioResult RunPolicyValueMirror(int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			return RunScenario("policy-value mirror", FirebatNaxxPolicies.PolicyValueDruid(), FirebatNaxxPolicies.PolicyValueZoo(), games, seed, config, maxTurns, verbose);
		}

		public static FirebatNaxxScenarioResult RunTrainedPolicyValueMirror(string modelPath, int games, long seed, SearchConfig config, int maxTurns = 80, bool verbose = false)
		{
			return RunScenario("trained policy-value mirror", FirebatNaxxPolicies.TrainedPolicyValueDruid(modelPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(modelPath), games, seed, config, maxTurns, verbose);
		}

		public static void PrintReport(FirebatNaxxBenchmarkReport report)
		{
			foreach (FirebatNaxxScenarioResult scenario in report.Scenarios)
				PrintScenario(scenario);

			FirebatNaxxScenarioResult candidateDruid = report.Scenarios.FirstOrDefault(s => s.Name == "candidate druid vs baseline zoo")
			                                      ?? report.Scenarios.FirstOrDefault(s => s.Name == "policy-value druid vs baseline zoo")
			                                      ?? report.Scenarios.FirstOrDefault(s => s.Name == "trained policy-value druid vs baseline zoo");
			FirebatNaxxScenarioResult candidateZoo = report.Scenarios.FirstOrDefault(s => s.Name == "baseline druid vs candidate zoo")
			                                    ?? report.Scenarios.FirstOrDefault(s => s.Name == "baseline druid vs policy-value zoo")
			                                    ?? report.Scenarios.FirstOrDefault(s => s.Name == "baseline druid vs trained policy-value zoo");
			if (candidateDruid != null && candidateZoo != null)
			{
				int candidateWins = candidateDruid.Player1Wins + candidateZoo.Player2Wins;
				int games = candidateDruid.Games.Count + candidateZoo.Games.Count;
				Console.WriteLine();
				Console.WriteLine($"Candidate vs baseline aggregate: {candidateWins}/{games} wins ({Percent(candidateWins, games):0.0}%).");
			}
		}

		public static void RunTuning(int games, long seed, SearchConfig baseConfig, int maxTurns = 80)
		{
			var presets = new Dictionary<string, SearchConfig>
			{
				["fast"] = new SearchConfig { MaxDepth = 6, MaxWidth = 50, CandidateLines = 8, OpponentDepth = 4, OpponentResponseLines = 5, TimeBudgetMs = Math.Min(1000, baseConfig.TimeBudgetMs) },
				["balanced"] = baseConfig.Clone(),
				["wide"] = new SearchConfig { MaxDepth = baseConfig.MaxDepth, MaxWidth = Math.Max(baseConfig.MaxWidth, 140), CandidateLines = 18, OpponentDepth = baseConfig.OpponentDepth, OpponentResponseLines = 10, TimeBudgetMs = baseConfig.TimeBudgetMs },
				["deep"] = new SearchConfig { MaxDepth = Math.Max(baseConfig.MaxDepth, 10), MaxWidth = baseConfig.MaxWidth, CandidateLines = baseConfig.CandidateLines, OpponentDepth = Math.Max(baseConfig.OpponentDepth, 8), OpponentResponseLines = baseConfig.OpponentResponseLines, TimeBudgetMs = baseConfig.TimeBudgetMs }
			};

			string bestName = null;
			int bestWins = int.MinValue;
			SearchConfig bestConfig = null;
			foreach (KeyValuePair<string, SearchConfig> preset in presets)
			{
				FirebatNaxxBenchmarkReport report = RunBenchmark(games, seed, preset.Value, maxTurns);
				FirebatNaxxScenarioResult candidateDruid = report.Scenarios.First(s => s.Name == "candidate druid vs baseline zoo");
				FirebatNaxxScenarioResult candidateZoo = report.Scenarios.First(s => s.Name == "baseline druid vs candidate zoo");
				int wins = candidateDruid.Player1Wins + candidateZoo.Player2Wins;
				Console.WriteLine($"{preset.Key}: candidate aggregate {wins}/{games * 2} ({Percent(wins, games * 2):0.0}%), avg move {report.Scenarios.Average(s => s.AverageMoveMs):0.0} ms");
				if (wins > bestWins)
				{
					bestWins = wins;
					bestName = preset.Key;
					bestConfig = preset.Value;
				}
			}

			Console.WriteLine();
			Console.WriteLine($"Best training preset: {bestName}");
			Console.WriteLine("Holdout:");
			PrintReport(RunBenchmark(games, seed + 100000, bestConfig, maxTurns));
		}

		private static FirebatNaxxScenarioResult RunScenario(string name, IBotPolicy player1Policy, IBotPolicy player2Policy,
			int games, long seed, SearchConfig config, int maxTurns, bool verbose)
		{
			var result = new FirebatNaxxScenarioResult(name, player1Policy.Name, player2Policy.Name);
			for (int i = 0; i < games; i++)
				result.Add(RunGame(player1Policy, player2Policy, seed + i, config, maxTurns, verbose));
			return result;
		}

		private static FirebatNaxxGameResult RunGame(IBotPolicy player1Policy, IBotPolicy player2Policy, long seed,
			SearchConfig config, int maxTurns, bool verbose)
		{
			var result = new FirebatNaxxGameResult
			{
				Seed = (int)seed,
				Player1Policy = player1Policy.Name,
				Player2Policy = player2Policy.Name,
				Player1Result = PlayState.INVALID,
				Player2Result = PlayState.INVALID
			};

			try
			{
				Game game = FirebatNaxxGameFactory.Create(seed);
				game.StartGame();
				ApplyMulligan(game, game.Player1, player1Policy);
				ApplyMulligan(game, game.Player2, player2Policy);
				game.MainReady();

				int decisions = 0;
				int nodes = 0;
				TimeSpan searchElapsed = TimeSpan.Zero;
				while (game.State != State.COMPLETE && game.Turn <= maxTurns && decisions < 1000)
				{
					IBotPolicy currentPolicy = game.CurrentPlayer == game.Player1 ? player1Policy : player2Policy;
					IBotPolicy opponentPolicy = game.CurrentPlayer == game.Player1 ? player2Policy : player1Policy;
					int currentPlayerId = game.CurrentPlayer.Id;

					BotTurnDecision decision = currentPolicy.SelectTurn(game, game.CurrentPlayer, new BotTurnContext(config, opponentPolicy));
					decisions++;
					nodes += decision.NodesVisited;
					searchElapsed += decision.Elapsed;

					if (!ProcessDecision(game, currentPlayerId, decision, verbose))
						break;
				}

				result.Player1Result = game.Player1.PlayState;
				result.Player2Result = game.Player2.PlayState;
				result.Turns = game.Turn;
				result.Decisions = decisions;
				result.NodesVisited = nodes;
				result.SearchElapsed = searchElapsed;
			}
			catch (Exception ex)
			{
				result.Error = ex.GetType().Name + ": " + ex.Message;
			}

			return result;
		}

		private static void ApplyMulligan(Game game, Controller controller, IBotPolicy policy)
		{
			if (controller.Choice == null)
				return;

			game.Process(ChooseTask.Mulligan(controller, policy.Mulligan(game, controller)));
		}

		private static bool ProcessDecision(Game game, int playerId, BotTurnDecision decision, bool verbose)
		{
			IReadOnlyList<PlayerTask> tasks = decision.Tasks;
			if (tasks.Count == 0)
				tasks = game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).Take(1).ToList();

			foreach (PlayerTask task in tasks)
			{
				if (game.State != State.RUNNING || game.CurrentPlayer.Id != playerId)
					break;

				if (verbose)
					Console.WriteLine($"{decision.SearchName} score={decision.Score} {task.FullPrint()}");

				if (!game.Process(task))
					return false;
			}

			return true;
		}

		private static void PrintScenario(FirebatNaxxScenarioResult scenario)
		{
			Console.WriteLine();
			Console.WriteLine(scenario.Name);
			Console.WriteLine($"{FirebatNaxxGameFactory.DruidName} ({scenario.Player1Policy}): {scenario.Player1Wins}/{scenario.Games.Count} wins ({Percent(scenario.Player1Wins, scenario.Games.Count):0.0}%)");
			Console.WriteLine($"{FirebatNaxxGameFactory.WarlockName} ({scenario.Player2Policy}): {scenario.Player2Wins}/{scenario.Games.Count} wins ({Percent(scenario.Player2Wins, scenario.Games.Count):0.0}%)");
			Console.WriteLine($"ties={scenario.Ties}, unfinished={scenario.Unfinished}, errors={scenario.Errors}, avgTurns={scenario.AverageTurns:0.0}, avgMoveMs={scenario.AverageMoveMs:0.0}, nodes={scenario.NodesVisited}");
			foreach (FirebatNaxxGameResult game in scenario.Games.Where(game => game.Error != null).Take(3))
				Console.WriteLine($"  seed {game.Seed}: {game.Error}");
		}

		private static double Percent(int count, int total)
		{
			return total == 0 ? 0 : count * 100.0 / total;
		}
	}
}
