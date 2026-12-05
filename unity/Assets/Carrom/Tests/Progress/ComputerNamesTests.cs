// Who the computer is called (owner, 5 December 2026): the owner's sixteen
// names, Remote Config's computer_names after a fetch. Each game draws its
// own at random, so the player meets them all and not the first three in seat
// order; a game never has two of one name, and never the player's own while
// the list has others.
//
// Pure managed code: dotnet/Carrom.Telemetry.Tests runs these without Unity too.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Game.Services;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class ComputerNamesTests
    {
        static readonly string[] OwnersNames =
        {
            "Samyutha", "Siddhu", "Aadhi", "Senthu", "Diya", "Johan", "Kashvi", "Krishita",
            "Rufus", "Nithya Priya", "Srinath", "Deepak", "Ramya", "Yukesh", "Kamalesh", "Gokulnath",
        };

        static string Json(IEnumerable<string> names) => "[" + string.Join(",", names.Select(n => "\"" + n + "\"")) + "]";

        [Test]
        public void TheComputersNamesAreTheOwnersSixteen()
        {
            Assert.That(ClientConfig.Defaults.ComputerNames, Is.EqualTo(OwnersNames),
                "a phone that has never fetched Remote Config names the computer from the owner's list");
            Assert.That(ClientConfig.Defaults.ComputerNames.Max(n => n.Length), Is.LessThanOrEqualTo(ClientConfig.LongestComputerName),
                "every default is a name the console could set too");
        }

        [Test]
        public void EachGameDrawsItsOwnNamesSoEveryNameComesUp()
        {
            var config = ClientConfig.Defaults;
            var random = new Random(7);
            var seen = new HashSet<string>();
            for (int game = 0; game < 400; game++) seen.UnionWith(config.DrawComputerNames(1, "Arjun", random));
            Assert.That(seen, Is.EquivalentTo(OwnersNames),
                "one-opponent games meet every name in the list, not only the first in seat order");
        }

        [Test]
        public void AGameNeverHasTwoComputersOfOneName()
        {
            var config = ClientConfig.Defaults;
            var random = new Random(11);
            for (int game = 0; game < 300; game++)
            {
                var names = config.DrawComputerNames(3, "Arjun", random);
                Assert.That(names.Count, Is.EqualTo(3), "a four-player game against the computer names all three computer seats");
                Assert.That(names, Is.Unique, "three computers at one board are three different people");
                Assert.That(OwnersNames, Is.SupersetOf(names), "every name comes from the list");
            }
        }

        [Test]
        public void TheComputerIsNeverNamedAfterThePlayer()
        {
            var config = ClientConfig.Defaults;
            var random = new Random(3);
            for (int game = 0; game < 300; game++)
                Assert.That(config.DrawComputerNames(3, " diya ", random), Has.None.EqualTo("Diya"),
                    "a player called Diya never plays a computer called Diya (case and spaces ignored)");
        }

        [Test]
        public void FewerNamesThanSeatsRepeatsANameRatherThanLeavingASeatUnnamed()
        {
            var one = ClientConfig.From(new Dictionary<string, string> { ["computer_names"] = "[\"Raju\"]" });
            Assert.That(one.DrawComputerNames(3, "Arjun", new Random(1)), Is.EqualTo(new[] { "Raju", "Raju", "Raju" }));
            Assert.That(one.DrawComputerNames(1, "raju", new Random(1)), Is.EqualTo(new[] { "Raju" }),
                "when the only name is the player's own, a namesake beats an empty seat");
            var two = ClientConfig.From(new Dictionary<string, string> { ["computer_names"] = "[\"Raju\",\"Ravi\"]" });
            var drawn = two.DrawComputerNames(3, "Arjun", new Random(5));
            Assert.That(drawn.Take(2), Is.Unique, "the list is used up before any name comes round again");
        }

        [Test]
        public void TheConsoleMayListUpTo32NamesOf14Characters()
        {
            var names = Enumerable.Range(1, ClientConfig.MaxComputerNames).Select(i => "Name" + i).ToList();
            var refused = new List<string>();
            Assert.That(ClientConfig.From(new Dictionary<string, string> { ["computer_names"] = Json(names) }, refused).ComputerNames, Is.EqualTo(names));
            Assert.That(refused, Is.Empty);

            names.Add("OneTooMany");
            var tooMany = ClientConfig.From(new Dictionary<string, string> { ["computer_names"] = Json(names) }, refused);
            Assert.That(tooMany.ComputerNames, Is.EqualTo(OwnersNames), "a list past the limit keeps the defaults");
            Assert.That(refused, Is.EqualTo(new[] { "computer_names" }), "and the log names it");

            var tooLong = ClientConfig.From(new Dictionary<string, string> { ["computer_names"] = "[\"Fifteen Letters\"]" });
            Assert.That(tooLong.ComputerNames, Is.EqualTo(OwnersNames), "a name past 14 characters throws out the list, as before");
        }
    }
}
