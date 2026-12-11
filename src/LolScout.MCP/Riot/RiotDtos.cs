using System.Text.Json;

namespace LolScout.MCP.Riot;

// DTOs da API da Riot (só os campos usados). Nomes em inglês para casar com o JSON da Riot.

public sealed record AccountDto(string Puuid, string? GameName, string? TagLine);

public sealed record SummonerDto(string Puuid, int ProfileIconId, long RevisionDate, long SummonerLevel);

public sealed record LeagueEntryDto(
    string? LeagueId, string QueueType, string? Tier, string? Rank, string? Puuid,
    int LeaguePoints, int Wins, int Losses, bool HotStreak, bool Veteran, bool FreshBlood, bool Inactive,
    MiniSeriesDto? MiniSeries);

public sealed record MiniSeriesDto(int Losses, string? Progress, int Target, int Wins);

public sealed record LeagueListDto(string? LeagueId, string? Tier, string? Name, string? Queue, List<LeagueItemDto> Entries);

public sealed record LeagueItemDto(string? Puuid, int LeaguePoints, string? Rank, int Wins, int Losses, bool HotStreak, bool Veteran, bool FreshBlood, bool Inactive);

public sealed record ChampionMasteryDto(
    string Puuid, int ChampionId, int ChampionLevel, int ChampionPoints, long LastPlayTime,
    int ChampionPointsSinceLastLevel, int ChampionPointsUntilNextLevel, int TokensEarned,
    int ChampionSeasonMilestone, int MarkRequiredForNextLevel);

public sealed record MatchDto(MatchMetadataDto Metadata, MatchInfoDto Info);

public sealed record MatchMetadataDto(string MatchId, List<string> Participants);

public sealed record MatchInfoDto(
    long GameCreation, long GameDuration, long? GameEndTimestamp, long GameStartTimestamp,
    string? GameMode, string? GameType, string? GameVersion, int QueueId, int MapId,
    List<ParticipantDto> Participants, List<TeamDto> Teams)
{
    /// <summary>Duração em segundos (partidas antigas vinham em ms).</summary>
    public double DuracaoSegundos => GameEndTimestamp is null && GameDuration > 100_000 ? GameDuration / 1000.0 : GameDuration;

    public DateTimeOffset Fim => DateTimeOffset.FromUnixTimeMilliseconds(
        GameEndTimestamp ?? GameStartTimestamp + (long)(DuracaoSegundos * 1000));

    public DateTimeOffset Inicio => DateTimeOffset.FromUnixTimeMilliseconds(GameStartTimestamp > 0 ? GameStartTimestamp : GameCreation);
}

public sealed record TeamDto(int TeamId, bool Win, List<BanDto>? Bans, ObjectivesDto? Objectives);
public sealed record BanDto(int ChampionId, int PickTurn);
public sealed record ObjectivesDto(ObjectiveDto? Baron, ObjectiveDto? Dragon, ObjectiveDto? Tower, ObjectiveDto? Champion, ObjectiveDto? RiftHerald, ObjectiveDto? Horde, ObjectiveDto? Inhibitor);
public sealed record ObjectiveDto(bool First, int Kills);

public sealed class ParticipantDto
{
    public string Puuid { get; set; } = "";
    public int ParticipantId { get; set; }
    public string? RiotIdGameName { get; set; }
    public string? RiotIdTagline { get; set; }
    public int ChampionId { get; set; }
    public string? ChampionName { get; set; }
    public int TeamId { get; set; }
    public string? TeamPosition { get; set; }
    public string? IndividualPosition { get; set; }
    public bool Win { get; set; }
    public bool GameEndedInEarlySurrender { get; set; }
    public bool GameEndedInSurrender { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public int ChampLevel { get; set; }
    public int TotalMinionsKilled { get; set; }
    public int NeutralMinionsKilled { get; set; }
    public int GoldEarned { get; set; }
    public int TotalDamageDealtToChampions { get; set; }
    public int TotalDamageTaken { get; set; }
    public int VisionScore { get; set; }
    public int WardsPlaced { get; set; }
    public int WardsKilled { get; set; }
    public int DetectorWardsPlaced { get; set; }
    public int DoubleKills { get; set; }
    public int TripleKills { get; set; }
    public int QuadraKills { get; set; }
    public int PentaKills { get; set; }
    public bool FirstBloodKill { get; set; }
    public int TurretKills { get; set; }
    public int Summoner1Id { get; set; }
    public int Summoner2Id { get; set; }
    public int Item0 { get; set; }
    public int Item1 { get; set; }
    public int Item2 { get; set; }
    public int Item3 { get; set; }
    public int Item4 { get; set; }
    public int Item5 { get; set; }
    public int Item6 { get; set; }
    public PerksDto? Perks { get; set; }
    public Dictionary<string, JsonElement>? Challenges { get; set; }

    public string RiotId => $"{RiotIdGameName}#{RiotIdTagline}";
    public int Cs => TotalMinionsKilled + NeutralMinionsKilled;
    public int[] Itens => [Item0, Item1, Item2, Item3, Item4, Item5, Item6];

    public double? Desafio(string nome) =>
        Challenges is not null && Challenges.TryGetValue(nome, out JsonElement v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble() : null;
}

public sealed record PerksDto(List<PerkStyleDto>? Styles);
public sealed record PerkStyleDto(string? Description, int Style, List<PerkSelectionDto>? Selections);
public sealed record PerkSelectionDto(int Perk);

// Timeline
public sealed record TimelineDto(MatchMetadataDto Metadata, TimelineInfoDto Info);
public sealed record TimelineInfoDto(long FrameInterval, List<FrameDto> Frames, List<TimelineParticipantDto>? Participants);
public sealed record TimelineParticipantDto(int ParticipantId, string Puuid);
public sealed record FrameDto(long Timestamp, Dictionary<string, ParticipantFrameDto> ParticipantFrames, List<EventDto> Events);
public sealed record ParticipantFrameDto(int ParticipantId, int Level, int Xp, int TotalGold, int CurrentGold, int MinionsKilled, int JungleMinionsKilled);
public sealed record EventDto(
    string Type, long Timestamp, int? KillerId, int? VictimId, List<int>? AssistingParticipantIds,
    int? TeamId, int? KillerTeamId, string? MonsterType, string? MonsterSubType, string? BuildingType,
    string? TowerType, string? LaneType, int? ItemId, int? ParticipantId, int? SkillSlot, string? LevelUpType);

// Spectator v5
public sealed record CurrentGameInfoDto(
    long GameId, string? GameType, long GameStartTime, int MapId, long GameLength, string? PlatformId,
    string? GameMode, List<BannedChampionDto>? BannedChampions, long? GameQueueConfigId,
    List<CurrentGameParticipantDto> Participants);

public sealed record BannedChampionDto(int PickTurn, int ChampionId, int TeamId);

public sealed record CurrentGameParticipantDto(
    long ChampionId, CurrentPerksDto? Perks, long ProfileIconId, bool Bot, long TeamId,
    string? Puuid, long Spell1Id, long Spell2Id, string? RiotId);

public sealed record CurrentPerksDto(List<long>? PerkIds, long PerkStyle, long PerkSubStyle);

public sealed record FeaturedGamesDto(List<CurrentGameInfoDto> GameList, long ClientRefreshInterval);

// Clash
public sealed record ClashPlayerDto(string? Puuid, string? TeamId, string? Position, string? Role);
public sealed record ClashTeamDto(string Id, int TournamentId, string? Name, int IconId, int Tier, string? Captain, string? Abbreviation, List<ClashPlayerDto>? Players);
public sealed record ClashTournamentDto(int Id, int ThemeId, string? NameKey, string? NameKeySecondary, List<ClashPhaseDto>? Schedule);
public sealed record ClashPhaseDto(int Id, long RegistrationTime, long StartTime, bool Cancelled);

// Status / rotação
public sealed record PlatformDataDto(string? Id, string? Name, List<string>? Locales, List<StatusDto>? Maintenances, List<StatusDto>? Incidents);
public sealed record StatusDto(int Id, string? MaintenanceStatus, string? IncidentSeverity, List<ContentDto>? Titles, List<UpdateDto>? Updates, string? CreatedAt, string? ArchiveAt, string? UpdatedAt, List<string>? Platforms);
public sealed record ContentDto(string? Locale, string? Content);
public sealed record UpdateDto(int Id, string? Author, bool Publish, List<ContentDto>? Translations, string? CreatedAt, string? UpdatedAt);
public sealed record ChampionInfoDto(int MaxNewPlayerLevel, List<int> FreeChampionIdsForNewPlayers, List<int> FreeChampionIds);
