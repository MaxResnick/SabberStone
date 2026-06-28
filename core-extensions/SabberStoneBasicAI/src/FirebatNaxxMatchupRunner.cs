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
using SabberStoneBasicAI.Meta;
using SabberStoneBasicAI.Nodes;
using SabberStoneBasicAI.Score;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI
{
	public static class FirebatNaxxMatchupRunner
	{
		private const string DruidName = "Firebat Combo Druid";
		private const string WarlockName = "Firebat Zoo Warlock";

		public static void Run(int games = 10, int maxDepth = 8, int maxWidth = 80, int maxTurns = 80,
			long? seed = 1, bool verbose = false)
		{
			ValidateDeck("Combo Druid", Decks.FirebatNaxxComboDruid);
			ValidateDeck("Zoo Warlock", Decks.FirebatNaxxZooWarlock);

			int druidWins = 0;
			int warlockWins = 0;
			int ties = 0;
			int unfinished = 0;
			int totalTurns = 0;
			var watch = Stopwatch.StartNew();

			for (int i = 0; i < games; i++)
			{
				var game = CreateGame(seed.HasValue ? seed + i : null);
				var druidScore = new ComboDruidScore();
				var warlockScore = new ZooWarlockScore();

				game.StartGame();
				ApplyMulligan(game, game.Player1, druidScore);
				ApplyMulligan(game, game.Player2, warlockScore);
				game.MainReady();

				int actions = 0;
				while (game.State != State.COMPLETE && game.Turn <= maxTurns && actions < 1000)
				{
					IScore score = game.CurrentPlayer == game.Player1 ? druidScore : warlockScore;
					if (!ProcessBestLine(game, score, maxDepth, maxWidth, verbose))
						break;
					actions++;
				}

				totalTurns += game.Turn;

				if (game.State != State.COMPLETE)
					unfinished++;
				else if (game.Player1.PlayState == PlayState.WON)
					druidWins++;
				else if (game.Player2.PlayState == PlayState.WON)
					warlockWins++;
				else
					ties++;

				Console.WriteLine(
					$"{i + 1,3}. {DruidName}: {game.Player1.PlayState}, {WarlockName}: {game.Player2.PlayState}, turns={game.Turn}, actions={actions}");
			}

			watch.Stop();

			Console.WriteLine();
			Console.WriteLine($"Games: {games}");
			Console.WriteLine($"{DruidName} wins: {druidWins}");
			Console.WriteLine($"{WarlockName} wins: {warlockWins}");
			Console.WriteLine($"Ties: {ties}");
			Console.WriteLine($"Unfinished: {unfinished}");
			Console.WriteLine($"Average turns: {(games == 0 ? 0 : totalTurns / (double)games):0.0}");
			Console.WriteLine($"Elapsed: {watch.Elapsed}");
		}

		private static Game CreateGame(long? seed)
		{
			return new Game(new GameConfig
			{
				StartPlayer = -1,
				Player1Name = DruidName,
				Player1HeroClass = CardClass.DRUID,
				Player1Deck = Decks.FirebatNaxxComboDruid,
				Player2Name = WarlockName,
				Player2HeroClass = CardClass.WARLOCK,
				Player2Deck = Decks.FirebatNaxxZooWarlock,
				FormatType = FormatType.FT_WILD,
				FillDecks = false,
				Shuffle = true,
				SkipMulligan = false,
				History = false,
				Logging = false,
				RandomSeed = seed
			});
		}

		private static void ApplyMulligan(Game game, Controller controller, IScore score)
		{
			if (controller.Choice == null)
				return;

			List<IPlayable> choices = controller.Choice.Choices
				.Select(id => game.IdEntityDic[id])
				.ToList();
			List<int> mulligan = score.MulliganRule().Invoke(choices);
			game.Process(ChooseTask.Mulligan(controller, mulligan));
		}

		private static bool ProcessBestLine(Game game, IScore score, int maxDepth, int maxWidth, bool verbose)
		{
			Controller player = game.CurrentPlayer;
			int playerId = player.Id;
			List<OptionNode> solutions = OptionNode.GetSolutions(game, playerId, score, maxDepth, maxWidth);

			if (solutions.Count == 0)
				return ProcessFallbackOption(game, verbose);

			var tasks = new List<PlayerTask>();
			solutions.OrderByDescending(solution => solution.Score).First().PlayerTasks(ref tasks);

			if (tasks.Count == 0)
				return ProcessFallbackOption(game, verbose);

			foreach (PlayerTask task in tasks)
			{
				if (verbose)
					Console.WriteLine(task.FullPrint());

				game.Process(task);

				if (game.State != State.RUNNING || game.CurrentPlayer.Id != playerId || game.CurrentPlayer.Choice != null)
					break;
			}

			return true;
		}

		private static bool ProcessFallbackOption(Game game, bool verbose)
		{
			PlayerTask option = game.CurrentPlayer.Options().FirstOrDefault();
			if (option == null)
				return false;

			if (verbose)
				Console.WriteLine(option.FullPrint());

			game.Process(option);
			return true;
		}

		private static void ValidateDeck(string name, List<Card> deck)
		{
			if (deck.Count != 30)
				throw new InvalidOperationException($"{name} has {deck.Count} cards; expected 30.");
		}
	}
}
