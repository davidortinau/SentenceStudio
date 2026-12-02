#nullable enable
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;

namespace SentenceStudio.Services
{
    public class TeacherService
    {
        private AiService _aiService;
        private SkillProfileRepository _skillRepository;
        private LearningResourceRepository _resourceRepository;
        private readonly IServiceProvider _serviceProvider;
        private readonly ISyncService? _syncService;
        private readonly IFileSystemService _fileSystem;
        private readonly ILogger<TeacherService> _logger;
        
        private List<VocabularyWord>? _words;

        public List<VocabularyWord>? Words {
            get {
                return _words;
            }
        }

        public TeacherService(IServiceProvider service, ILogger<TeacherService> logger, ISyncService? syncService = null)
        {
            _aiService = service.GetRequiredService<AiService>();
            _skillRepository = service.GetRequiredService<SkillProfileRepository>();
            _resourceRepository = service.GetRequiredService<LearningResourceRepository>();
            _serviceProvider = service;
            _syncService = syncService;
            _fileSystem = service.GetRequiredService<IFileSystemService>();
            _logger = logger;
        }

        public async Task<List<Challenge>?> GetChallenges(string resourceID, int numberOfSentences, string skillProfileID)
        {
            var watch = new Stopwatch();
            watch.Start();

            var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
            var userProfile = await userProfileRepo.GetAsync();
            var resource = await _resourceRepository.GetResourceAsync(resourceID, userProfile?.Id);

            if (resource is null || resource.Vocabulary is null || !resource.Vocabulary.Any())
                return null;

            var random = new Random();
            
            _words = resource.Vocabulary.OrderBy(t => random.Next()).Take(numberOfSentences).ToList();

            var skillProfile = await _skillRepository.GetSkillProfileAsync(skillProfileID, userProfile?.Id);
            
            // Get user's native language and use resource's language as target
            string nativeLanguage = userProfile?.NativeLanguage ?? "English";
            string targetLanguage = resource.Language ?? userProfile?.TargetLanguage ?? "Korean";
            
            var prompt = string.Empty;     
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GetChallenges.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { 
                    terms = _words, 
                    number_of_sentences = numberOfSentences, 
                    skills = skillProfile?.Description,
                    native_language = nativeLanguage,
                    target_language = targetLanguage
                });
            }

            // //Debug.WriteLine(prompt);
            try
            {
                var response = await _aiService.SendPrompt<SentencesResponse>(prompt);
                watch.Stop();
                _logger.LogDebug("Received response in: {Elapsed}", watch.Elapsed);

                if (response != null && response.Sentences != null)
                {
                    return response.Sentences;
                }
                else
                {
                    _logger.LogWarning("Reply or Sentences is null");
                    return new List<Challenge>();
                }
            }
            catch (Exception ex)
            {
                // Handle any exceptions that occur during the process
                _logger.LogError(ex, "Error occurred in GetChallenges");
                return new List<Challenge>();
            }
        }

        public async Task<string?> SaveChallenges(Challenge item)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            
            try
            {
                db.Challenges.Add(item);
                await db.SaveChangesAsync();
                
                _syncService?.TriggerSyncAsync().ConfigureAwait(false);
                
                return item.Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in SaveChallenges");
                return null;
            }
        }

        public async Task<int> SaveGrade(GradeResponse item)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            
            try
            {
                db.GradeResponses.Add(item);
                await db.SaveChangesAsync();
                
                _syncService?.TriggerSyncAsync().ConfigureAwait(false);
                
                return item.Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in SaveGrade");
                return -1;
            }
        }

        /// <summary>
        /// Grades a Translation answer. Throws when the AI call fails or returns no grade, so the
        /// caller can tell the learner instead of recording a 0% attempt.
        /// </summary>
        public async Task<GradeResponse> GradeTranslation(string userInput, string originalSentence, string recommendedTranslation, string? targetLanguage = null, string? nativeLanguage = null)
        {
            try
            {
                // Get language context if not provided
                if (string.IsNullOrEmpty(targetLanguage) || string.IsNullOrEmpty(nativeLanguage))
                {
                    var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
                    var userProfile = await userProfileRepo.GetAsync();
                    nativeLanguage ??= userProfile?.NativeLanguage ?? "English";
                    targetLanguage ??= userProfile?.TargetLanguage ?? "Korean";
                }
                
                var prompt = string.Empty;     
                using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeTranslation.scriban-txt");
                using (StreamReader reader = new StreamReader(templateStream))
                {
                    var template = Template.Parse(await reader.ReadToEndAsync());
                    prompt = await template.RenderAsync(new { 
                        original_sentence = originalSentence, 
                        recommended_translation = recommendedTranslation, 
                        user_input = userInput,
                        native_language = nativeLanguage,
                        target_language = targetLanguage
                    });

                    // //Debug.WriteLine(prompt);
                }

                // A failed or missing grade is reported to the caller, never turned into an
                // empty 0% grade that would be recorded as the learner's attempt.
                var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning, reasoningEffort: "minimal");
                return response ?? throw new InvalidOperationException("AI grading returned no response.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in GradeTranslation");
                throw;
            }
        }

        public async Task<string> Translate(string userInput)
        {
            try
            {
                var prompt = string.Empty;     
                using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("Translate.scriban-txt");
                using (StreamReader reader = new StreamReader(templateStream))
                {
                    var template = Template.Parse(await reader.ReadToEndAsync());
                    prompt = await template.RenderAsync(new { user_input = userInput});

                    // //Debug.WriteLine(prompt);
                }

                var response = await _aiService.SendPrompt<string>(prompt);
                return response;
            }catch(Exception ex){
                _logger.LogError(ex, "Error occurred in Translate");
                return string.Empty;
            }
        }

        public Task<GradeResponse> GradeTargetWordSentence(string userInput, VocabularyWord word, string? targetLanguage = null, string? nativeLanguage = null)
        {
            ArgumentNullException.ThrowIfNull(word);

            var targetWord = word.TargetLanguageTerm ?? string.Empty;
            var targetMeaning = word.NativeLanguageTerm ?? string.Empty;

            // Pass empty userMeaning — the target word context is provided separately
            // via targetWord/targetWordMeaning parameters so the template's dedicated
            // target-word section handles grading criteria. Passing an instruction like
            // "Use X to mean Y" as userMeaning biases the AI toward definition-style
            // grading instead of natural contextual usage.
            return GradeSentence(userInput, string.Empty, targetLanguage, nativeLanguage, targetWord, targetMeaning);
        }

        public async Task<GradeResponse> GradeSentence(
            string userInput,
            string userMeaning,
            string? targetLanguage = null,
            string? nativeLanguage = null,
            string? targetWord = null,
            string? targetWordMeaning = null)
        {
            try
            {
                // Get language context if not provided
                if (string.IsNullOrEmpty(targetLanguage) || string.IsNullOrEmpty(nativeLanguage))
                {
                    var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
                    var userProfile = await userProfileRepo.GetAsync();
                    nativeLanguage ??= userProfile?.NativeLanguage ?? "English";
                    targetLanguage ??= userProfile?.TargetLanguage ?? "Korean";
                }
                
                var prompt = string.Empty;     
                using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeSentence.scriban-txt");
                using (StreamReader reader = new StreamReader(templateStream))
                {
                    var template = Template.Parse(await reader.ReadToEndAsync());
                    prompt = await template.RenderAsync(new { 
                        user_input = userInput, 
                        user_meaning = userMeaning,
                        native_language = nativeLanguage,
                        target_language = targetLanguage,
                        target_word = targetWord,
                        target_word_meaning = targetWordMeaning
                    });

                    // //Debug.WriteLine(prompt);
                }

                var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning, reasoningEffort: "minimal");
                return response ?? throw new InvalidOperationException("AI grading returned no response.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in GradeSentence");
                throw;
            }
        }

        /// <summary>
        /// Grades a Describe a Scene description. Throws when the AI call fails or returns no
        /// grade, so the caller can tell the learner instead of recording a 0% result.
        /// </summary>
        public async Task<GradeResponse> GradeDescription(string myDescription, string aiDescription, string? targetLanguage = null, string? nativeLanguage = null)
        {
            try
            {
                // Get language context if not provided
                if (string.IsNullOrEmpty(targetLanguage) || string.IsNullOrEmpty(nativeLanguage))
                {
                    var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
                    var userProfile = await userProfileRepo.GetAsync();
                    nativeLanguage ??= userProfile?.NativeLanguage ?? "English";
                    targetLanguage ??= userProfile?.TargetLanguage ?? "Korean";
                }
                
                var prompt = string.Empty;     
                using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeMyDescription.scriban-txt");
                using (StreamReader reader = new StreamReader(templateStream))
                {
                    var template = Template.Parse(await reader.ReadToEndAsync());
                    prompt = await template.RenderAsync(new { 
                        my_description = myDescription, 
                        ai_description = aiDescription,
                        native_language = nativeLanguage,
                        target_language = targetLanguage
                    });

                    // //Debug.WriteLine(prompt);
                }

                // A failed or missing grade is reported to the caller, never turned into an
                // empty 0% grade that would be recorded as the learner's result.
                var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning, reasoningEffort: "minimal");
                return response ?? throw new InvalidOperationException("AI grading returned no response.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in GradeDescription");
                throw;
            }
        }


    }






}
