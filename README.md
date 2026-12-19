# Sentence Studio

<img width="1920" height="1080" alt="04-wall" src="https://github.com/user-attachments/assets/2dd39318-5625-4487-87b6-362a76490f31" />

Sentence Studio is a language learning application that empowers learners to practice their target language through interactive, AI-powered exercises. The key advantage of this tool over other language learning platforms is that you can bring your own vocabulary and curriculum. This allows you to focus on exercises targeted at what you are studying and learning elsewhere, rather than being overwhelmed with different skills and contexts.

Whether you're following a textbook, taking a class, or working with a tutor, Sentence Studio lets you import your specific vocabulary lists and practice the exact grammar patterns you need to master. This targeted approach ensures your practice time directly supports your primary learning goals.

## Overview

Sentence Studio leverages artificial intelligence to create engaging language learning experiences across multiple platforms. Whether you're a beginner building foundational skills or an advanced learner refining your command of the language, the application provides structured practice opportunities that mirror effective classroom instruction methods.

### Bring Your Own Curriculum

The power of Sentence Studio lies in its ability to work with your existing learning materials. You can import:

- **Custom Vocabulary Lists**: CSV files with your specific vocabulary from textbooks, classes, or personal study
- **Grammar Focus Areas**: Text files outlining the specific grammar patterns you're working on
- **Themed Content**: Vocabulary and exercises organized around topics relevant to your studies

#### Example Usage

For a lesson focused on daily routines using present simple tense, you might create:

**Vocabulary File ([docs/examples/Lesson1-vocab.csv](docs/examples/Lesson1-vocab.csv)):**
```csv
English,Translation,Category,Example Sentence
wake up,despertarse,Daily Routine,I wake up at 7 AM every day.
breakfast,desayuno,Daily Routine,I eat breakfast with my family.
work,trabajar,Daily Activities,She works in an office downtown.
study,estudiar,Daily Activities,He studies English every evening.
```

**Skills File ([docs/examples/Lesson1-skills.txt](docs/examples/Lesson1-skills.txt)):**
```
Grammar Focus: Present Simple Tense
- Forming positive statements with regular verbs
- Using "be" verb forms (am, is, are)
- Basic sentence structure: Subject + Verb + Object

Communication Goals:
- Introducing yourself and others
- Describing daily habits and routines
- Expressing preferences and dislikes
```

This targeted approach ensures your practice sessions directly reinforce what you're learning in your primary course or textbook.

## App Screenshots

<img alt="Main Activities Dashboard" src="https://github.com/user-attachments/assets/0a0ed8ca-b6f5-4083-82d8-d31cb635236a" width="600">

*Main dashboard showing various learning activities with customizable learning resources and skills*

<img alt="Vocabulary Matching Exercise" src="https://github.com/user-attachments/assets/632c6972-90be-4fb0-91ab-29a4a9e8e94e" width="600">

*Interactive vocabulary matching game with Korean-English pairs*

<img alt="Shadowing Practice with Audio" src="https://github.com/user-attachments/assets/363f41a4-16ef-46d5-b9cc-9d6cdbf42cc4" width="600">

*Shadowing exercise with audio waveform visualization and pronunciation guidance*

### Core Learning Features

- **AI-Powered Conversation Practice**: Engage in natural conversations with AI tutoring that provides immediate feedback and guidance
- **Sentence Building Exercises**: Interactive activities that help learners construct grammatically correct and contextually appropriate sentences
- **Photo Description Activities**: Visual prompts that encourage descriptive language use and vocabulary expansion
- **Cloze Exercises**: Fill-in-the-blank activities that reinforce grammar patterns and vocabulary retention
- **Translation Practice**: Bidirectional translation exercises that develop cross-linguistic competency
- **Vocabulary Matching**: Systematic vocabulary building through context-based matching activities
- **Shadowing Practice**: Audio-based pronunciation and rhythm development exercises
- **Writing Assignments**: Guided writing tasks with AI feedback and scoring
- **Scene Description**: Visual storytelling exercises that develop narrative and descriptive skills

### Technical Architecture

- **Native apps**: iOS and macOS in .NET with SwiftUI, Android in .NET with Jetpack Compose, published with NativeAOT for phones
- **MAUI apps**: the [.NET MAUI](https://docs.microsoft.com/en-us/dotnet/maui/) apps still ship, sharing the Blazor Razor UI with the web app
- **Web**: a Blazor web app and an ASP.NET Core API, hosted with Aspire
- **AI Integration**: [OpenAI API](https://platform.openai.com/) for intelligent content generation, assessment, and personalized feedback
- **Text-to-Speech**: [ElevenLabs](https://elevenlabs.io/) integration for high-quality pronunciation modeling
- **Data Persistence**: PostgreSQL with EF Core on the server; on devices, SQLite through plain SQL (native apps) or EF Core (MAUI, for now)
- **Sync**: the server decides; native apps use the sync v2 protocol (`docs/sync-contract.md`), MAUI uses CoreSync until it moves to the same device layer
- **Offline Capability**: Local data storage enabling practice sessions without internet connectivity
- **Template Engine**: [Scriban](https://github.com/scriban/scriban) for dynamic prompt generation and content customization

## System Requirements

### Development Environment

- **.NET 9.0 SDK or later** (targeting .NET 10.0 frameworks)
- **Visual Studio 2022** (version 17.8 or later), **Visual Studio Code** with C# extensions, or **JetBrains Rider**
- **MAUI Workloads**: Install using `dotnet workload install maui`

### Platform-Specific Requirements

#### Windows Development
- Windows 10 version 1903 (build 18362) or later
- Windows App SDK for Windows target framework

#### macOS Development  
- macOS 12.0 (Monterey) or later
- Xcode 14.0 or later for iOS/macOS targets

#### Mobile Development
- Android API level 21 (Android 5.0) or later
- iOS 12.2 or later

## Development Environment Setup

### 1. Install .NET and MAUI Workloads

```bash
# Install .NET 9.0 SDK or later
# Download from: https://dotnet.microsoft.com/download

# Install MAUI workloads
dotnet workload install maui

# Verify installation
dotnet workload list
```

### 2. Clone and Restore Dependencies

```bash
# Clone the repository
git clone https://github.com/davidortinau/SentenceStudio.git
cd SentenceStudio

# Navigate to source directory
cd src

# Restore NuGet packages
dotnet restore
```

### 3. API Keys and Secrets

Sentence Studio requires API keys for AI and text-to-speech functionality. Obtain the following keys before proceeding:

| Secret | Required | Where to get it |
|--------|----------|-----------------|
| **OpenAI API Key** | Yes | https://platform.openai.com/api-keys |
| **ElevenLabs API Key** | Yes | https://elevenlabs.io/app/speech-synthesis |
| **Syncfusion License Key** | Optional | https://www.syncfusion.com/account/downloads |
| **HuggingFace Token** | Optional | https://huggingface.co/settings/tokens |

See `secrets.template.json` at the repo root for the full key structure.

#### Option A: Running with .NET Aspire (recommended)

When running through the AppHost, secrets are managed centrally and passed to all services automatically. Set them once in the AppHost project:

```bash
cd src/SentenceStudio.AppHost

dotnet user-secrets set "Parameters:openaikey" "sk-proj-your-key-here"
dotnet user-secrets set "Parameters:elevenlabskey" "sk_your-key-here"
dotnet user-secrets set "Parameters:syncfusionkey" "your-license-key-here"
dotnet user-secrets set "Parameters:feedbackhmackey" "a-dedicated-random-value-of-at-least-32-characters"
```

The AppHost passes shared service keys to the appropriate projects via `WithEnvironment()` at runtime. The dedicated feedback HMAC key is forwarded only to the API. You do not need to configure secrets in each individual project when using Aspire.

#### Option B: Running individual projects without Aspire

If you run a project standalone (not through the AppHost), set its secrets directly:

**Api:**
```bash
cd src/SentenceStudio.Api
dotnet user-secrets set "AI:OpenAI:ApiKey" "sk-proj-your-key-here"
dotnet user-secrets set "ElevenLabsKey" "sk_your-key-here"
```

**WebApp:**
```bash
cd src/SentenceStudio.WebApp
dotnet user-secrets set "Settings:OpenAIKey" "sk-proj-your-key-here"
```

The WebApp needs no ElevenLabs key: speech goes through the API's `/api/v1/speech/*` endpoints.

#### Option C: MAUI mobile/desktop apps (without Aspire)

MAUI apps read from `appsettings.json` in the AppLib project. This file is gitignored:

```bash
cp src/SentenceStudio.AppLib/appsettings.template.json src/SentenceStudio.AppLib/appsettings.json
# Edit src/SentenceStudio.AppLib/appsettings.json with your actual keys
```

**Security note:** The `appsettings.json` files containing secrets are gitignored. Never commit real API keys to version control. Use `dotnet user-secrets` for all server-side projects.

## Building and Running

### Build Commands

```bash
# Navigate to source directory
cd src

# Build for specific platforms
dotnet build SentenceStudio/SentenceStudio.csproj -f net10.0-maccatalyst
dotnet build SentenceStudio/SentenceStudio.csproj -f net10.0-android
dotnet build SentenceStudio/SentenceStudio.csproj -f net10.0-ios
dotnet build SentenceStudio/SentenceStudio.csproj -f net10.0-windows10.0.19041.0
```

### Running the Application

#### Desktop (macOS Catalyst)
```bash
dotnet build -t:Run -f net10.0-maccatalyst SentenceStudio/SentenceStudio.csproj
```

#### Desktop (Windows)
```bash
dotnet build -t:Run -f net10.0-windows10.0.19041.0 SentenceStudio/SentenceStudio.csproj
```

#### Mobile Deployment
Use Visual Studio or Visual Studio Code with the MAUI extension to deploy to physical devices or emulators.

## Project Structure

```
SentenceStudio/
├── src/
│   ├── SentenceStudio/              # Main MAUI application
│   │   ├── Pages/                   # Application pages and views
│   │   ├── Services/                # Business logic and AI integration
│   │   ├── Data/                    # Data access and repositories
│   │   ├── Models/                  # Data models and view models
│   │   └── Resources/               # Assets, fonts, and localization
│   ├── SentenceStudio.Shared/       # Shared models and utilities
│   ├── SentenceStudio.Web/          # Web components (if applicable)
│   ├── SentenceStudio.AppHost/      # Application hosting configuration
│   └── SentenceStudio.ServiceDefaults/ # Default service configurations
└── docs/                            # Documentation and specifications
```

## Data Storage

### Server

PostgreSQL through EF Core in `src/SentenceStudio.Api`, the only host that applies migrations
(`docs/deploy-runbook.md`). The server is the source of truth: it applies every change a device
sends, computes progress from answer history, and runs the data repairs.

### Native apps (iOS, Android)

Plain SQL on `Microsoft.Data.Sqlite`, no EF Core, so the apps publish with NativeAOT:

- One database per signed-in learner, `device.sqlite`, in the app's data folder.
- Schema in `src/SentenceStudio.DeviceData/Schema/NNN_*.sql`, applied in order by `PRAGMA user_version`.
- Changes queue in an outbox and sync through `/api/sync/v2/push` and `/pull` (`docs/sync-contract.md`).
- Build switch: `-p:NativeDataLayer=Device`; NativeAOT: `-p:NativeAot=true -p:_IsPublishing=true`.

`tests/SentenceStudio.Sync.Simulation.Tests` runs several devices offline and online against
the real sync code on PostgreSQL and checks they all match the server.

### MAUI apps

SQLite through EF Core (`sstudio.db3`), synced with
[CoreSync](https://github.com/adospace/mauireactor-core-sync). They move onto the native apps'
device layer next (`docs/maui-device-layer-plan.md`); CoreSync is retired after that.

**Database Management**: For viewing a device database during development:
- **macOS**: [SQLite Browser](https://sqlitebrowser.org)
- **Windows**: [DB Browser for SQLite](https://sqlitebrowser.org)
- **Cross-platform**: [SQLiteStudio](https://sqlitestudio.pl)

## Troubleshooting

### Common Build Issues

**Error: NETSDK1045 - .NET SDK version not supported**
- Ensure you have .NET 9.0 SDK or later installed
- Verify with: `dotnet --version`

**Missing MAUI workloads**
- Install required workloads: `dotnet workload install maui`
- Repair if needed: `dotnet workload repair`

**API Key Issues**
- Verify environment variables are set correctly
- Check that API keys are valid and have sufficient quotas
- Ensure `appsettings.json` is properly formatted (mobile only)

### Platform-Specific Issues

**iOS/macOS Development**
- Ensure Xcode is installed and up to date
- Verify Apple Developer account configuration
- Check provisioning profiles for device deployment

**Android Development**
- Install Android SDK components through Visual Studio
- Verify Android emulator configuration
- Check device USB debugging settings

### Runtime Issues

**AI Features Not Working**
- Verify OpenAI API key is configured and valid
- Check internet connectivity for AI service calls
- Review application logs for API error messages

**Text-to-Speech Not Working**
- Verify the API's ElevenLabs key (`ElevenLabsKey`, or `Parameters:elevenlabskey` under Aspire); the WebApp and the MAUI apps hold none
- Check audio permissions on mobile devices
- Ensure device audio output is functioning

## Contributing

This is an educational language learning application designed to demonstrate effective pedagogical approaches through technology. Contributions that enhance the learning experience, improve accessibility, or extend platform support are welcome.

### Development Guidelines

- Follow .NET and MAUI best practices
- Maintain consistency with MauiReactor MVU patterns
- Ensure cross-platform compatibility
- Include appropriate error handling and user feedback
- Respect user privacy and data protection principles

### Code Quality

- Use meaningful variable and method names
- Include XML documentation for public APIs
- Follow established coding conventions
- Write unit tests for business logic components
- Ensure responsive UI design across form factors

For more detailed development specifications, see the documentation in the `docs/` directory.

## License

This project is licensed under the MIT License - see the LICENSE file for details.

## Support

For technical issues, feature requests, or educational methodology discussions, please use the GitHub Issues system to ensure proper tracking and community visibility.
