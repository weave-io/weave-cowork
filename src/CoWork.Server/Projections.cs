namespace CoWork.Server;

/// <summary>The tables the inline projections keep. A rebuild empties them (children first) and replays the events.
/// Not in the list, on purpose: `events`, and the tables of secrets and sign-ins (`logins`, `runner_secrets`, `invite_codes`), which no event holds, `updater_heard` (when the updater last reported), and `memory_texts` (people's memory texts, kept out of the events so Forget deletes them).</summary>
public static class Projections
{
    public static readonly string[] Tables =
    {
        "canvas_actions", "canvas_services", "canvas_versions", "canvas_history", "document_updates", "canvas_documents", "document_authors", "document_versions", "document_suggestions", "document_writers", "document_sources", "document_editors", "whiteboard_steps", "canvases_made_from", "canvases", "thread_canvases", "canvas_package_files", "canvas_packages", "project_canvas_packages", "artifact_files", "artifact_versions", "artifacts", "open_turns", "runner_positions", "thread_agents", "threads", "reactions", "posts", "channel_members", "channels",
        "invites", "agents", "people", "service_sign_ins", "service_channels", "services", "members", "settings", "projects", "project_members", "project_agents", "workspaces", "work_grants", "work_grant_people", "work_runners", "tasks", "task_threads",
        "pools", "sandboxes", "model_usage", "project_network", "thread_egress", "budgets", "thread_budgets", "project_usage",
        "model_providers", "agent_models", "connections", "connection_kinds", "connection_packages", "connection_services", "task_access", "standing_access", "task_pushes", "standing_tools",
        "hosting_updates", "hosting", "saved_posts", "reminders", "pins", "direct_allowed", "scheduled_messages", "files", "thread_labels", "custom_emoji",
        "automation_run_steps", "automation_runs", "automation_todo", "automation_versions", "automations",
        "memories", "memory_days", "memory_loads", "memory_sources", "memory_settings", "memory_person_loads",
        "libraries", "library_team_agents", "library_enabled", "library_fact_posts", "library_facts", "library_cards",
        "filing_queue", "library_topics", "library_topic_changes", "library_channels", "filing_rounds",
        "threads_to_archive",
        "side_reads",
    };

    public static void Clear(ProjectionContext x)
    {
        foreach (var t in Tables) x.Execute($"DELETE FROM {t}");
    }
}
