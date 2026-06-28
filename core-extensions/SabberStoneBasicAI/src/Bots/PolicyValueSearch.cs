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
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public interface IPolicyValueBotPolicy : IBotPolicy
	{
		IPolicyValueNet PolicyValueNet { get; }
	}

	public sealed class PolicyValueSearch : ISearch
	{
		private const double PolicyTargetScoreTemperature = 25000.0;
		private readonly IPolicyValueNet _policyValueNet;

		public PolicyValueSearch(IPolicyValueNet policyValueNet)
		{
			_policyValueNet = policyValueNet;
		}

		public string Name => "policy-value-search";

		public BotTurnDecision Search(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy, SearchConfig config)
		{
			var watch = Stopwatch.StartNew();
			int nodesVisited = 0;
			List<TurnLine> candidates = PolicyValueTurnLineEnumerator.Enumerate(
				game,
				playerId,
				evaluator,
				_policyValueNet,
				config.MaxDepth,
				config.MaxWidth,
				config.CandidateLines,
				watch,
				config.TimeBudgetMs,
				ref nodesVisited);

			if (candidates.Count == 0)
				return Fallback(game, watch, nodesVisited);

			TurnLine best = null;
			int bestScore = int.MinValue;
			var scoredCandidates = new List<ScoredTurnLine>();
			foreach (TurnLine candidate in candidates)
			{
				if (watch.ElapsedMilliseconds >= config.TimeBudgetMs)
					break;

				int score = ScoreAfterOpponentReply(candidate.Game, playerId, evaluator, opponentPolicy, config.ForOpponent(), watch, config.TimeBudgetMs, ref nodesVisited);
				scoredCandidates.Add(new ScoredTurnLine(candidate, score));
				if (best == null || score > bestScore)
				{
					best = candidate;
					bestScore = score;
				}
			}

			if (best == null)
				best = candidates.OrderByDescending(candidate => candidate.Score).First();
			if (scoredCandidates.Count == 0)
				scoredCandidates.AddRange(candidates.Select(candidate => new ScoredTurnLine(candidate, candidate.Score)));

			watch.Stop();
			return new BotTurnDecision(best.Tasks, bestScore, watch.Elapsed, Name, nodesVisited, BuildRootActionTargets(scoredCandidates));
		}

		private static int ScoreAfterOpponentReply(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy,
			SearchConfig opponentConfig, Stopwatch watch, int totalTimeBudgetMs, ref int nodesVisited)
		{
			if (game.State != State.RUNNING || game.CurrentPlayer.Id == playerId || opponentPolicy == null)
				return evaluator.Evaluate(game, playerId).Score;

			int remainingMs = Math.Max(50, totalTimeBudgetMs - (int)watch.ElapsedMilliseconds);
			opponentConfig.TimeBudgetMs = Math.Min(opponentConfig.TimeBudgetMs, remainingMs);
			IPolicyValueNet opponentNet = (opponentPolicy as IPolicyValueBotPolicy)?.PolicyValueNet;
			List<TurnLine> replies = PolicyValueTurnLineEnumerator.Enumerate(
				game,
				game.CurrentPlayer.Id,
				opponentPolicy.Evaluator,
				opponentNet,
				opponentConfig.MaxDepth,
				opponentConfig.MaxWidth,
				opponentConfig.CandidateLines,
				watch,
				totalTimeBudgetMs,
				ref nodesVisited);

			if (replies.Count == 0)
				return evaluator.Evaluate(game, playerId).Score;

			TurnLine opponentBest = replies.OrderByDescending(reply => reply.Score).First();
			return evaluator.Evaluate(opponentBest.Game, playerId).Score;
		}

		private static BotTurnDecision Fallback(Game game, Stopwatch watch, int nodesVisited)
		{
			PlayerTask option = game.CurrentPlayer.Options().FirstOrDefault(task => !(task is ConcedeTask));
			watch.Stop();
			return new BotTurnDecision(option == null ? new List<PlayerTask>() : new List<PlayerTask> { option }, 0, watch.Elapsed, "fallback", nodesVisited);
		}

		private static IReadOnlyDictionary<string, double> BuildRootActionTargets(IReadOnlyList<ScoredTurnLine> scoredLines)
		{
			var scored = scoredLines
				.Where(line => line.Line.Tasks.Count > 0)
				.ToList();
			if (scored.Count == 0)
				return new Dictionary<string, double>();

			double maxScaled = scored.Max(line => line.Score / PolicyTargetScoreTemperature);
			var raw = new Dictionary<string, double>();
			foreach (ScoredTurnLine line in scored)
			{
				string key = FirebatNaxxPolicyValueNet.ActionKey(line.Line.Tasks[0]);
				double value = Math.Exp(Math.Max(-40.0, line.Score / PolicyTargetScoreTemperature - maxScaled));
				if (!raw.ContainsKey(key))
					raw[key] = 0;
				raw[key] += value;
			}

			double total = raw.Values.Sum();
			if (total <= 0)
				return raw.ToDictionary(kvp => kvp.Key, kvp => 1.0 / raw.Count);
			return raw.ToDictionary(kvp => kvp.Key, kvp => kvp.Value / total);
		}

		private sealed class ScoredTurnLine
		{
			public ScoredTurnLine(TurnLine line, int score)
			{
				Line = line;
				Score = score;
			}

			public TurnLine Line { get; }
			public int Score { get; }
		}
	}

	internal static class PolicyValueTurnLineEnumerator
	{
		private const int PriorScoreScale = 700;

		public static List<TurnLine> Enumerate(Game root, int playerId, IEvaluator evaluator, IPolicyValueNet policyValueNet,
			int maxDepth, int maxWidth, int maxLines, Stopwatch watch, int totalTimeBudgetMs, ref int nodesVisited)
		{
			var frontier = new List<TurnLine>
			{
				new TurnLine(root.Clone(resetRandomSeed: false), new List<PlayerTask>(), evaluator.Evaluate(root, playerId).Score)
			};
			var leaves = new List<TurnLine>();

			for (int depth = 0; depth < maxDepth && frontier.Count > 0; depth++)
			{
				var nextByHash = new Dictionary<string, TurnLine>();
				foreach (TurnLine line in frontier)
				{
					if (watch.ElapsedMilliseconds >= totalTimeBudgetMs)
						break;

					Game lineGame = line.Game;
					if (lineGame.State != State.RUNNING || lineGame.CurrentPlayer.Id != playerId)
					{
						leaves.Add(line);
						continue;
					}

					List<PlayerTask> options = lineGame.CurrentPlayer.Options()
						.Where(task => !(task is ConcedeTask))
						.ToList();

					if (options.Count == 0)
					{
						leaves.Add(line);
						continue;
					}

					IReadOnlyDictionary<string, double> priors = policyValueNet?.Predict(lineGame, playerId, options).ActionPriors
					                                         ?? new Dictionary<string, double>();
					foreach (PlayerTask option in OrderByPrior(options, priors, maxWidth))
					{
						if (watch.ElapsedMilliseconds >= totalTimeBudgetMs)
							break;

						Game clone = lineGame.Clone(resetRandomSeed: false);
						if (!clone.Process(option))
							continue;

						nodesVisited++;
						var tasks = new List<PlayerTask>(line.Tasks) { option };
						double prior = priors.TryGetValue(FirebatNaxxPolicyValueNet.ActionKey(option), out double p) ? p : 0;
						int score = evaluator.Evaluate(clone, playerId).Score + (int)(prior * PriorScoreScale);
						var next = new TurnLine(clone, tasks, score);

						if (clone.State != State.RUNNING || clone.CurrentPlayer.Id != playerId || option is EndTurnTask)
						{
							leaves.Add(next);
							continue;
						}

						string hash = clone.Hash(GameTag.LAST_CARD_PLAYED, GameTag.ENTITY_ID);
						if (!nextByHash.TryGetValue(hash, out TurnLine existing) || next.Score > existing.Score)
							nextByHash[hash] = next;
					}
				}

				frontier = nextByHash.Values
					.OrderByDescending(line => line.Score)
					.Take(maxWidth)
					.ToList();
			}

			leaves.AddRange(frontier);
			return leaves
				.OrderByDescending(line => line.Score)
				.Take(maxLines)
				.ToList();
		}

		private static IEnumerable<PlayerTask> OrderByPrior(List<PlayerTask> options, IReadOnlyDictionary<string, double> priors, int maxWidth)
		{
			int limit = Math.Max(maxWidth, 1);
			return options
				.OrderByDescending(option => priors.TryGetValue(FirebatNaxxPolicyValueNet.ActionKey(option), out double prior) ? prior : 0)
				.Take(limit);
		}
	}
}
