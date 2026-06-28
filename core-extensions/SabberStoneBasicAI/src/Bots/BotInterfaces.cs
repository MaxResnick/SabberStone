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
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public interface IBotPolicy
	{
		string Name { get; }
		IEvaluator Evaluator { get; }
		List<int> Mulligan(Game game, Controller controller);
		BotTurnDecision SelectTurn(Game game, Controller controller, BotTurnContext context);
	}

	public interface IEvaluator
	{
		string Name { get; }
		EvaluationResult Evaluate(Game game, int playerId);
	}

	public interface ISearch
	{
		string Name { get; }
		BotTurnDecision Search(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy, SearchConfig config);
	}

	public sealed class BotTurnContext
	{
		public BotTurnContext(SearchConfig searchConfig, IBotPolicy opponentPolicy)
		{
			SearchConfig = searchConfig;
			OpponentPolicy = opponentPolicy;
		}

		public SearchConfig SearchConfig { get; }
		public IBotPolicy OpponentPolicy { get; }
	}

	public sealed class BotTurnDecision
	{
		public BotTurnDecision(IReadOnlyList<PlayerTask> tasks, int score, TimeSpan elapsed, string searchName, int nodesVisited,
			IReadOnlyDictionary<string, double> rootActionTargets = null)
		{
			Tasks = tasks;
			Score = score;
			Elapsed = elapsed;
			SearchName = searchName;
			NodesVisited = nodesVisited;
			RootActionTargets = rootActionTargets == null
				? new Dictionary<string, double>()
				: new Dictionary<string, double>(rootActionTargets);
		}

		public IReadOnlyList<PlayerTask> Tasks { get; }
		public int Score { get; }
		public TimeSpan Elapsed { get; }
		public string SearchName { get; }
		public int NodesVisited { get; }
		public IReadOnlyDictionary<string, double> RootActionTargets { get; }
	}

	public sealed class EvaluationResult
	{
		public EvaluationResult(int score, IDictionary<string, int> features = null)
		{
			Score = score;
			Features = features == null
				? new Dictionary<string, int>()
				: new Dictionary<string, int>(features);
		}

		public int Score { get; }
		public IReadOnlyDictionary<string, int> Features { get; }
	}

	public sealed class SearchConfig
	{
		public int MaxDepth { get; set; } = 8;
		public int MaxWidth { get; set; } = 80;
		public int CandidateLines { get; set; } = 12;
		public int OpponentResponseLines { get; set; } = 8;
		public int OpponentDepth { get; set; } = 6;
		public int TimeBudgetMs { get; set; } = 2000;
		public int MctsIterations { get; set; } = 160;
		public double MctsExploration { get; set; } = 1.5;

		public SearchConfig Clone()
		{
			return new SearchConfig
			{
				MaxDepth = MaxDepth,
				MaxWidth = MaxWidth,
				CandidateLines = CandidateLines,
				OpponentResponseLines = OpponentResponseLines,
				OpponentDepth = OpponentDepth,
				TimeBudgetMs = TimeBudgetMs,
				MctsIterations = MctsIterations,
				MctsExploration = MctsExploration
			};
		}

		public SearchConfig ForOpponent()
		{
			var clone = Clone();
			clone.MaxDepth = OpponentDepth;
			clone.CandidateLines = OpponentResponseLines;
			clone.TimeBudgetMs = Math.Max(50, TimeBudgetMs / 3);
			return clone;
		}
	}
}
