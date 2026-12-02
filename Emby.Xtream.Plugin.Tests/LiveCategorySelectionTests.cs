using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Emby.Xtream.Plugin.Client.Models;
using Emby.Xtream.Plugin.Service;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static Task LegacyLiveCategoriesPreserveSelectionsAsync()
        {
            var xml = new XmlSerializer(typeof(PluginConfiguration));
            var selected = (PluginConfiguration)xml.Deserialize(new StringReader(
                "<PluginConfiguration><SelectedLiveCategoryIds><int>7</int></SelectedLiveCategoryIds></PluginConfiguration>"));
            var unrestricted = (PluginConfiguration)xml.Deserialize(new StringReader("<PluginConfiguration />"));
            var channels = new List<LiveStreamInfo>
            {
                new LiveStreamInfo { StreamId = 1, CategoryId = 7, Num = 20 },
                new LiveStreamInfo { StreamId = 2, CategoryId = 8, Num = 30 },
            };
            Assert(LiveTvService.ApplyChannelFilters(channels, selected).Single().Num == 20,
                "an existing nonempty list retains its visible lineup and original channel numbers");
            Assert(LiveTvService.ApplyChannelFilters(channels, unrestricted).Count == 2,
                "an existing empty list remains unfiltered on upgrade");
            return Task.CompletedTask;
        }

        private static Task SelectedLiveCategoriesNeverWidenAsync()
        {
            var config = new PluginConfiguration { LiveCategoryMode = "selected", SelectedLiveCategoryIds = new[] { 7 } };
            var available = new List<LiveStreamInfo> { new LiveStreamInfo { StreamId = 2, CategoryId = 8 } };
            Assert(LiveTvService.ApplyChannelFilters(available, config).Count == 0,
                "a selected category's disappearance cannot expose the unselected backup");
            Assert(config.SelectedLiveCategoryIds.SequenceEqual(new[] { 7 }), "a missing category ID is retained");
            available.Add(new LiveStreamInfo { StreamId = 1, CategoryId = 7 });
            Assert(LiveTvService.ApplyChannelFilters(available, config).Single().StreamId == 1,
                "a matching reappearing category is selected without any settings change");
            config.SelectedLiveCategoryIds = new int[0];
            Assert(LiveTvService.ApplyChannelFilters(available, config).Count == 0,
                "explicit Selected mode with no selections must stay empty");
            config.SelectedLiveCategoryIds = null;
            Assert(LiveTvService.ApplyChannelFilters(available, config).Count == 0,
                "explicit Selected mode with an absent ID list must stay empty");
            return Task.CompletedTask;
        }

        private static Task AllLiveCategoriesPreserveSavedPicksAsync()
        {
            var available = new List<LiveStreamInfo>
            {
                new LiveStreamInfo { StreamId = 1, CategoryId = 7 },
                new LiveStreamInfo { StreamId = 2, CategoryId = 8 },
                new LiveStreamInfo { StreamId = 3 },
                new LiveStreamInfo { StreamId = 4, CategoryId = 7, IsAdult = 1 },
            };
            var config = new PluginConfiguration { LiveCategoryMode = "all", SelectedLiveCategoryIds = new[] { 7 } };
            var xml = new XmlSerializer(typeof(PluginConfiguration));
            using (var writer = new StringWriter())
            {
                xml.Serialize(writer, config);
                config = (PluginConfiguration)xml.Deserialize(new StringReader(writer.ToString()));
            }
            Assert(LiveTvService.ApplyChannelFilters(available, config).Select(c => c.StreamId).SequenceEqual(new[] { 1, 2, 3 }),
                "All mode ignores remembered IDs and includes uncategorized channels, but keeps adult filtering");
            config.LiveCategoryMode = "selected";
            Assert(LiveTvService.ApplyChannelFilters(available, config).Single().StreamId == 1,
                "restoring Selected mode uses the retained picks after restart");
            return Task.CompletedTask;
        }
    }
}
