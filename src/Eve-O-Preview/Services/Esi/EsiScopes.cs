using System;
using System.Collections.Generic;
using System.Linq;

namespace EveOPreview.Services.Esi;

/// <summary>The complete registration is available in Custom. Only the reviewed subset is preselected.</summary>
internal static class EsiScopes
{
    // Use the same requirements for background work, HTTP and cache access.
    public static IReadOnlyList<string> ReadOnline { get; } = Array.AsReadOnly<string>(["esi-location.read_online.v1"]);
    public static IReadOnlyList<string> ReadLocation { get; } = Array.AsReadOnly<string>(["esi-location.read_location.v1"]);
    public static IReadOnlyList<string> ReadShipType { get; } = Array.AsReadOnly<string>(["esi-location.read_ship_type.v1"]);
    public static IReadOnlyList<string> ReadImplants { get; } = Array.AsReadOnly<string>(["esi-clones.read_implants.v1"]);
    public static IReadOnlyList<string> ReadSkills { get; } = Array.AsReadOnly<string>(["esi-skills.read_skills.v1"]);
    public static IReadOnlyList<string> ReadSkillQueue { get; } = Array.AsReadOnly<string>(["esi-skills.read_skillqueue.v1"]);
    public static IReadOnlyList<string> WriteWaypoint { get; } = Array.AsReadOnly<string>(["esi-ui.write_waypoint.v1"]);

    internal static bool Allows(IReadOnlyList<string> granted, IReadOnlyList<string> required) =>
        required.All(scope => granted.Contains(scope, StringComparer.Ordinal));

    public static IReadOnlyList<string> Recommended { get; } = Array.AsReadOnly<string>([
        // Character status and training
        .. ReadOnline,
        .. ReadLocation,
        .. ReadShipType,
        .. ReadImplants,
        .. ReadSkills,
        .. ReadSkillQueue,

        // Hunting and travel
        "esi-characters.read_fatigue.v1",
        "esi-characters.read_contacts.v1",
        "esi-corporations.read_contacts.v1",
        "esi-alliances.read_contacts.v1",
        "esi-killmails.read_killmails.v1",
        "esi-killmails.read_corporation_killmails.v1",

        // Fleet and navigation
        "esi-fleets.read_fleet.v1",
        "esi-fleets.write_fleet.v1",
        .. WriteWaypoint,

        // Saved fittings, inventory and mining
        "esi-fittings.read_fittings.v1",
        "esi-fittings.write_fittings.v1",
        "esi-assets.read_assets.v1",
        "esi-assets.read_corporation_assets.v1",
        "esi-corporations.read_divisions.v1",
        "esi-industry.read_character_mining.v1",
        "esi-industry.read_corporation_mining.v1",

        // Structure lookup, fuel, infrastructure and access lists
        "esi-search.search_structures.v1",
        "esi-universe.read_structures.v1",
        "esi-characters.read_corporation_roles.v1",
        "esi-corporations.read_structures.v1",
        "esi-corporations.read_starbases.v1",
        "esi-structures.read_corporation.v1",
        "esi-structures.read_character.v1",
        "esi-access.read_lists.v1"
    ]);

    // Keep this union in sync with the Developer Portal, including legacy entries.
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly<string>([
        .. Recommended,
        "publicData",
        "esi-calendar.respond_calendar_events.v1",
        "esi-calendar.read_calendar_events.v1",
        "esi-mail.organize_mail.v1",
        "esi-mail.read_mail.v1",
        "esi-mail.send_mail.v1",
        "esi-wallet.read_character_wallet.v1",
        "esi-wallet.read_corporation_wallet.v1",
        "esi-clones.read_clones.v1",
        "esi-corporations.read_corporation_membership.v1",
        "esi-planets.manage_planets.v1",
        "esi-ui.open_window.v1",
        "esi-characters.write_contacts.v1",
        "esi-markets.structure_markets.v1",
        "esi-characters.read_loyalty.v1",
        "esi-characters.read_chat_channels.v1",
        "esi-characters.read_medals.v1",
        "esi-characters.read_standings.v1",
        "esi-characters.read_agents_research.v1",
        "esi-industry.read_character_jobs.v1",
        "esi-markets.read_character_orders.v1",
        "esi-characters.read_blueprints.v1",
        "esi-contracts.read_character_contracts.v1",
        "esi-corporations.track_members.v1",
        "esi-wallet.read_corporation_wallets.v1",
        "esi-characters.read_notifications.v1",
        "esi-corporations.read_titles.v1",
        "esi-corporations.read_blueprints.v1",
        "esi-contracts.read_corporation_contracts.v1",
        "esi-corporations.read_standings.v1",
        "esi-industry.read_corporation_jobs.v1",
        "esi-markets.read_corporation_orders.v1",
        "esi-corporations.read_container_logs.v1",
        "esi-planets.read_customs_offices.v1",
        "esi-corporations.read_facilities.v1",
        "esi-corporations.read_medals.v1",
        "esi-characters.read_titles.v1",
        "esi-characters.read_fw_stats.v1",
        "esi-corporations.read_fw_stats.v1",
        "esi-corporations.read_projects.v1",
        "esi-corporations.read_freelance_jobs.v1",
        "esi-characters.read_freelance_jobs.v1",
        "esi-activities.read_character.v1",
        "esi.activity.char:read",
        "esi.cosmetic.char:read"
    ]);
}
