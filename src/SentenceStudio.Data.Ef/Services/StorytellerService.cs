#nullable enable
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using Scriban;
using SentenceStudio.Abstractions;

namespace SentenceStudio.Services
{
    public class StorytellerService
    {
        private AiService _aiService;
        private SentenceStudio.Data.Stores.ILearningResourceAppStore _resourceRepo;
        private SentenceStudio.Data.Stores.ISkillProfileEditStore _skillRepository;
        private StoryRepository _storyRepository;
        private readonly IServiceProvider _serviceProvider;
        private readonly ISyncService? _syncService;
        private readonly IFileSystemService _fileSystem;
        private readonly ILogger<StorytellerService> _logger;
        
        private List<VocabularyWord>? _words;

        public List<VocabularyWord>? Words {
            get {
                return _words;
            }
        }

        public StorytellerService(IServiceProvider service, ILogger<StorytellerService> logger, ISyncService? syncService = null)
        {
            _aiService = service.GetRequiredService<AiService>();
            _resourceRepo = service.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceAppStore>();
            _skillRepository = service.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileEditStore>();
            _storyRepository = service.GetRequiredService<StoryRepository>();
            _serviceProvider = service;
            _syncService = syncService;
            _fileSystem = service.GetRequiredService<IFileSystemService>();
            _logger = logger;
        }

        public async Task<Story?> TellAStory(string resourceId, int numberOfWords, string skillID)
        {
            var watch = new Stopwatch();
            watch.Start();

            var userProfileRepo = _serviceProvider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>();
            var userProfile = await userProfileRepo.GetAsync();
            var resource = await _resourceRepo.GetResourceAsync(resourceId, userProfile?.Id);
            if (resource is null || resource.Vocabulary is null)
                return null;

            _words = resource.Vocabulary
                .Where(w => !string.IsNullOrWhiteSpace(w.NativeLanguageTerm) && !string.IsNullOrWhiteSpace(w.TargetLanguageTerm))
                .OrderBy(_ => Guid.NewGuid())
                .Take(numberOfWords)
                .ToList();

            var skillProfile = await _skillRepository.GetSkillProfileAsync(skillID, userProfile?.Id);

            // Get user's native language and use resource's language as target
            string nativeLanguage = userProfile?.NativeLanguage ?? "English";
            string targetLanguage = resource.Language ?? userProfile?.TargetLanguage ?? "Korean";

            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("TellAStory.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { 
                    terms = _words, 
                    skills = skillProfile?.Description,
                    native_language = nativeLanguage,
                    target_language = targetLanguage
                });
            }


            try
            {
                var response = await _aiService.SendPrompt<StorytellerResponse>(prompt);
                watch.Stop();
                _logger.LogDebug("Received response in: {Elapsed}", watch.Elapsed);

                // An answer without a story ends as a failed call does, below.
                var story = response?.Story
                    ?? throw new InvalidOperationException("The storyteller answer had no story.");

                story.ListID = resourceId;
                story.SkillID = skillID;

                await _storyRepository.SaveAsync(story);

                return story;
            }
            catch (Exception ex)
            {
                // Handle any exceptions that occur during the process
                _logger.LogError(ex, "Error occurred in TellAStory");
                return new();
            }
        }
    }
}
