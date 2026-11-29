using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Coach;

/// <summary>
/// The list Sam's workspace keeps its conversation in: written on whichever thread a turn's answer
/// came back on, read by the page on its own.
/// </summary>
public class SnapshotListTests
{
    [Fact]
    public async Task AReaderNeverSeesAWriteHalfDone()
    {
        const int least = 64;
        var list = new SnapshotList<int>();
        list.Update(_ => Enumerable.Range(0, least));

        using var stop = new CancellationTokenSource();
        using var reading = new ManualResetEventSlim();
        var reader = Task.Factory.StartNew(() =>
        {
            var reads = 0L;
            while (!stop.IsCancellationRequested)
            {
                reading.Set();

                // The read the page makes of the timeline: a sorted copy.
                var seen = list.OrderBy(n => n).ToList();
                if (seen.Count < least)
                {
                    throw new InvalidOperationException($"read {seen.Count} items of a list that never held fewer than {least}");
                }

                reads++;
            }

            return reads;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            reading.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the reader's thread starts");
            for (var round = 0; round < 20_000; round++)
            {
                // The whole content rebuilt, as the durable transcript's renumbering does.
                list.Update(current => current.Take(least).Concat(Enumerable.Range(0, round % 8)));
                list.Add(round);
                list.InsertRange(0, [round, round]);
                list.AddRange(list.Where(n => n == round).Take(1));
                list.Sort((a, b) => a.CompareTo(b));
                list[0] = round;
                list.RemoveAll(n => n < 0);
            }
        }
        finally
        {
            stop.Cancel();
        }

        (await reader).Should().BeGreaterThan(0, "the reader was not thrown out of its loop");
    }

    [Fact]
    public void EnumeratingGivesTheListAsItWasWhenTheReadBegan()
    {
        var list = new SnapshotList<string>();
        list.Add("one");
        list.Add("two");

        using var enumerator = list.GetEnumerator();
        list.Add("three");
        list.Clear();

        var seen = new List<string>();
        while (enumerator.MoveNext())
        {
            seen.Add(enumerator.Current);
        }

        seen.Should().Equal("one", "two");
        list.Should().BeEmpty();
    }

    [Fact]
    public void AddingAQueryOverTheListItselfSeesWhatItHasAddedSoFar()
    {
        // "The local ones not here yet", as a reopened session merges its own questions: the
        // second of two alike is not added, because by then the first one is here.
        var list = new SnapshotList<string>();
        list.Add("hello");

        list.AddRange(new[] { "yes", "yes", "hello", "no" }.Where(local => !list.Any(here => here == local)));

        list.Should().Equal("hello", "yes", "no");
    }

    [Fact]
    public void ItIsNotACollectionLinqWouldCopyInTwoSteps()
    {
        // LINQ copies an ICollection<T> through Count and then CopyTo; a list that grew between
        // the two is the "Destination array was not long enough" this type exists to prevent.
        typeof(SnapshotList<int>).Should().NotBeAssignableTo<ICollection<int>>();
        typeof(SnapshotList<int>).Should().NotBeAssignableTo<System.Collections.ICollection>();
    }

    [Fact]
    public void TheNewestItemIsReadInOneStep()
    {
        var list = new SnapshotList<string>();
        list.LastOrDefault().Should().BeNull();

        list.AddRange(["one", "two"]);

        list.LastOrDefault().Should().Be("two");
        list.Count.Should().Be(2);
        list[1].Should().Be("two");
        list.FindIndex(item => item == "two").Should().Be(1);
        list.FindLastIndex(item => item == "none").Should().Be(-1);
    }
}
