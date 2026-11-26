using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Data;

/// <summary>Inserts starter content the first time the DB is created.</summary>
public static class SeedData
{
    public static void EnsureSeeded(AppDbContext db, string seedPassword)
    {
        EnsureUsers(db, seedPassword);
        EnsureSettings(db);
        EnsureTaskReports(db);
        EnsureRequests(db);
        EnsureContacts(db);
        EnsureRoadmap(db);

        // Backfill: any pre-existing user without a role (from before roles existed) becomes Admin.
        var roleless = db.Users.Where(u => u.Role == null || u.Role == "").ToList();
        if (roleless.Count > 0)
        {
            foreach (var u in roleless) u.SetCapabilities(admin: true, read: true, write: true, delete: true, mentor: true);
            db.SaveChanges();
        }

        if (db.Projects.Any() || db.Solutions.Any() || db.Scripts.Any())
            return;

        db.Projects.AddRange(
            new Project
            {
                Name = "SCVMM",
                Summary = "System Center Virtual Machine Manager — managing our virtualization hosts, clusters and VM templates.",
                ThumbnailUrl = "/img/seed/scvmm.jpg",
                Tags = "virtualization, hyper-v, vmm",
                CreatedBy = "System", UpdatedBy = "System", OwnerUsername = OwnerRef.NA,
                HowToUseHtml = "<p>Document here how the team uses SCVMM day to day: connecting the console, deploying VMs from templates, managing hosts and clusters.</p>",
                BuildDocsHtml = "<p>Document here how SCVMM was built: prerequisites, SQL back end, service accounts, installation steps and configuration.</p>",
            },
            new Project
            {
                Name = "MDT",
                Summary = "Microsoft Deployment Toolkit — imaging and OS deployment for workstations and servers.",
                ThumbnailUrl = "/img/seed/mdt.jpg",
                Tags = "deployment, imaging, osd",
                CreatedBy = "System", UpdatedBy = "System", OwnerUsername = OwnerRef.NA,
                HowToUseHtml = "<p>Document here how to run task sequences, import drivers and applications, and deploy an image.</p>",
                BuildDocsHtml = "<p>Document here how the MDT deployment share was built and configured, including WDS/PXE and boot images.</p>",
            }
        );

        var network = new Solution
        {
            Title = "No network connectivity on a workstation",
            Category = "Network",
            Summary = "First-line checks and fixes when a machine has no network / limited connectivity.",
            ThumbnailUrl = "/img/seed/network.jpg",
            Tags = "connectivity, dns, dhcp",
            CreatedBy = "System", UpdatedBy = "System",
            ContentHtml = "<p><strong>Symptoms:</strong> no internet access, \"limited connectivity\", or the machine has no valid IP address.</p>"
                + "<p><strong>Steps:</strong></p>"
                + "<ol>"
                + "<li>Confirm the physical connection: check the Ethernet cable / switch port, or that Wi‑Fi is connected to the right network.</li>"
                + "<li>Open an <strong>elevated</strong> Command Prompt or PowerShell and run <code>ipconfig /all</code>. Confirm the adapter has a valid IPv4 address, subnet mask and default gateway (not a <code>169.254.x.x</code> APIPA address).</li>"
                + "<li>Renew the DHCP lease: <code>ipconfig /release</code> then <code>ipconfig /renew</code>.</li>"
                + "<li>Flush the DNS cache: <code>ipconfig /flushdns</code>, then test name resolution with <code>nslookup</code> against an internal host (e.g. your domain controller).</li>"
                + "<li>If it still fails, reset the network stack using the linked <em>Reset network stack</em> script below and reboot.</li>"
                + "</ol>",
        };
        var teams = new Solution
        {
            Title = "Microsoft Teams cache issues",
            Category = "Teams",
            Summary = "Resolve sign-in loops, missing chats and freezes by clearing the Teams cache.",
            ThumbnailUrl = "/img/seed/teams.jpg",
            Tags = "teams, cache, sign-in",
            CreatedBy = "System", UpdatedBy = "System",
            ContentHtml = "<p><strong>Symptoms:</strong> Teams won't finish loading, is stuck in a sign-in loop, freezes, or shows missing/old chats.</p>"
                + "<p><strong>Steps:</strong></p>"
                + "<ol>"
                + "<li>Fully quit Teams: right-click the Teams icon in the system tray and choose <em>Quit</em> (or end the <code>ms-teams.exe</code> / <code>Teams.exe</code> processes in Task Manager). Clearing the cache while Teams is running won't stick.</li>"
                + "<li>Delete the cache folder for the current user: new Teams — <code>%LocalAppData%\\Packages\\MSTeams_8wekyb3d8bbwe\\LocalCache</code>; classic Teams — <code>%AppData%\\Microsoft\\Teams</code>. (The linked <em>Clear Microsoft Teams cache</em> script below does this for you.)</li>"
                + "<li>Restart Teams and sign in again. The first launch is slower while the cache rebuilds.</li>"
                + "</ol>",
        };
        // How-to solutions (previously seeded as FAQs; merged into Solutions).
        var howtos = new[]
        {
            new Solution { Title = "How do I request a VPN account?", Category = "Accounts", Tags = "vpn, access, request, how-to",
                Summary = "Who to contact and what to include when requesting VPN access.",
                CreatedBy = "System", UpdatedBy = "System",
                ContentHtml = "<p><strong>Who it's for:</strong> staff who need to reach internal systems while working off-site.</p>"
                    + "<p><strong>How to request it:</strong></p>"
                    + "<ol>"
                    + "<li>Open a ticket on the Service Desk under <strong>Network &rarr; VPN Access</strong>.</li>"
                    + "<li>Include your <strong>username</strong>, <strong>department</strong>, the <strong>business reason</strong>, and your <strong>manager's approval</strong> (CC them on the request).</li>"
                    + "<li>Access is normally granted within <strong>one business day</strong>. You'll receive the client download link and setup steps in the ticket reply.</li>"
                    + "</ol>"
                    + "<p><strong>Note:</strong> VPN accounts are personal — don't share credentials. Access is reviewed periodically and removed when no longer needed.</p>" },
            new Solution { Title = "How do I reset my domain password?", Category = "Accounts", Tags = "password, reset, domain, how-to",
                Summary = "Self-service and IT-assisted password reset options.",
                CreatedBy = "System", UpdatedBy = "System",
                ContentHtml = "<p><strong>If you know your current password (on the corporate network):</strong></p>"
                    + "<ol><li>Press <code>Ctrl+Alt+Del</code> and choose <strong>Change a password</strong>.</li>"
                    + "<li>Enter your old password, then a new one that meets the policy (min. length, upper/lower, number).</li></ol>"
                    + "<p><strong>If you're locked out or off-network:</strong> contact the IT Service Desk to have it reset — you'll get a temporary password and be prompted to change it at next sign-in.</p>"
                    + "<p><strong>Tips:</strong> after a reset, update the saved password on your phone (Wi-Fi/mail) and any mapped drives, or you may get lockouts from the old password retrying.</p>" },
            new Solution { Title = "How do I connect to a shared network printer?", Category = "Printing", Tags = "printer, network, drivers, how-to",
                Summary = "Adding a shared printer by its share path.",
                CreatedBy = "System", UpdatedBy = "System",
                ContentHtml = "<p><strong>Steps:</strong></p>"
                    + "<ol>"
                    + "<li>Open <strong>Run</strong> (<code>Win+R</code>), type <code>\\\\your-print-server</code> and press Enter to browse the print server.</li>"
                    + "<li>Double-click the printer you need (its name usually includes the floor/room). The driver installs automatically — this can take a minute.</li>"
                    + "<li>Print a <strong>test page</strong> (Printer properties &rarr; General &rarr; Print Test Page) to confirm.</li>"
                    + "</ol>"
                    + "<p><strong>If it fails:</strong> confirm you're on the corporate network (or VPN), and that you know the exact print-server name — ask the Service Desk if unsure.</p>" },
            new Solution { Title = "Why is my Outlook not sending or receiving email?", Category = "Email", Tags = "outlook, email, connectivity, how-to",
                Summary = "First checks when Outlook stops syncing.",
                CreatedBy = "System", UpdatedBy = "System",
                ContentHtml = "<p><strong>Symptoms:</strong> new mail isn't arriving, messages sit in the Outbox, or the folder list looks stale.</p>"
                    + "<p><strong>First checks:</strong></p>"
                    + "<ol>"
                    + "<li>Look at the status bar at the bottom of Outlook. If it reads <em>Working Offline</em>, toggle <strong>Send / Receive &rarr; Work Offline</strong> off.</li>"
                    + "<li>If it reads <em>Disconnected</em> or <em>Trying to connect</em>, confirm the machine has network/internet (open a website) and, if remote, that the VPN is connected.</li>"
                    + "<li>Force a sync with <strong>Send / Receive All Folders</strong> (<code>F9</code>).</li>"
                    + "<li>Still stuck? Fully close and reopen Outlook.</li>"
                    + "</ol>"
                    + "<p><strong>If it persists:</strong> raise a Service Desk ticket noting whether other apps have internet and whether webmail works (that tells us if it's the client or the account).</p>" },
        };
        db.Solutions.AddRange(network, teams);
        db.Solutions.AddRange(howtos);

        db.Scripts.AddRange(
            new Script
            {
                Title = "Reset network stack",
                Description = "Flushes DNS, resets Winsock and the TCP/IP stack, then renews the DHCP lease. Run as Administrator; reboot afterwards for the Winsock reset to fully apply.",
                Language = "powershell",
                Code = "# Reset the Windows network stack, then renew the DHCP lease.\n"
                    + "# Run in an ELEVATED (Administrator) prompt, then reboot.\n"
                    + "ipconfig /flushdns\n"
                    + "netsh winsock reset\n"
                    + "netsh int ip reset\n"
                    + "ipconfig /release\n"
                    + "ipconfig /renew",
                Solution = network,
            },
            new Script
            {
                Title = "Clear Microsoft Teams cache",
                Description = "Closes Teams and clears its cache for the current user — covers both new Teams and classic Teams. Run as the affected user (not elevated).",
                Language = "powershell",
                Code = "# Clear the Microsoft Teams cache (new + classic). Run as the affected user.\n"
                    + "Get-Process ms-teams, Teams -ErrorAction SilentlyContinue | Stop-Process -Force\n"
                    + "Start-Sleep -Seconds 2\n"
                    + "# New Teams\n"
                    + "Remove-Item -Recurse -Force \"$env:LOCALAPPDATA\\Packages\\MSTeams_8wekyb3d8bbwe\\LocalCache\\*\" -ErrorAction SilentlyContinue\n"
                    + "# Classic Teams\n"
                    + "Remove-Item -Recurse -Force \"$env:APPDATA\\Microsoft\\Teams\\*\" -ErrorAction SilentlyContinue\n"
                    + "Write-Host 'Teams cache cleared. Reopen Teams and sign in.'",
                Solution = teams,
            }
        );

        db.SaveChanges();
    }

    /// <summary>Seed the starter reports (idempotent).</summary>
    public static void EnsureTaskReports(AppDbContext db)
    {
        if (db.TaskReports.Any()) return;

        var now = DateTime.UtcNow;
        var reports = new[]
        {
            new TaskReport { Title = "Azure Consumption", Category = "Azure", Tags = "azure, cost, cloud",
                Summary = "Monthly Azure cost and consumption breakdown.",
                ContentHtml = "<p>Monthly Azure spend and consumption by subscription and service. Attach the latest export below.</p>" },
            new TaskReport { Title = "Servers Weekly Backup", Category = "Backup", Tags = "backup, servers, weekly",
                Summary = "Weekly backup status across all servers.",
                ContentHtml = "<p>Weekly backup success/failure status per server. Attach the latest weekly backup report below.</p>" },
            new TaskReport { Title = "Hardware Inventory", Category = "Inventory", Tags = "inventory, hardware, assets",
                Summary = "Current hardware inventory across the department.",
                ContentHtml = "<p>Current inventory of servers, workstations and peripherals. Attach the latest inventory export below.</p>" },
            new TaskReport { Title = "Subscriptions", Category = "Subscriptions", Tags = "subscriptions, licensing, renewals",
                Summary = "Active software / service subscriptions and renewal dates.",
                ContentHtml = "<p>Active subscriptions, seats and renewal dates. Attach the latest subscriptions report below.</p>" },
            new TaskReport { Title = "Software Violation", Category = "Compliance", Tags = "compliance, licensing, audit",
                Summary = "Unlicensed or non-compliant software findings.",
                ContentHtml = "<p>Findings of unlicensed or non-compliant software from the latest audit. Attach the report below.</p>" },
        };
        foreach (var r in reports) { r.CreatedAt = r.UpdatedAt = now; r.CreatedBy = r.UpdatedBy = "System"; r.OwnerUsername = OwnerRef.NA; }
        db.TaskReports.AddRange(reports);
        db.SaveChanges();
    }

    /// <summary>Seed the Queue with the two confirmed entries (idempotent). The rest of the
    /// department's request types are written by the team through the approval queue.</summary>
    public static void EnsureRequests(AppDbContext db)
    {
        if (db.Requests.Any()) return;

        var now = DateTime.UtcNow;
        var requests = new[]
        {
            new Request
            {
                Title = "Microsoft 365 subscription", Category = "Subscriptions",
                Tags = "microsoft 365, licence, subscription, approval",
                Handling = "Approval: Service Desk Manager",
                Summary = "A new or extended Microsoft 365 licence for a user.",
                ContentHtml =
                    "<p>Raise the request against the user who needs the licence, naming the plan and the reason.</p>"
                  + "<h3>Approval</h3>"
                  + "<p>One approval, from the <strong>Service Desk Manager</strong>. "
                  + "Nothing is assigned until that approval is in.</p>"
                  + "<h3>After approval</h3>"
                  + "<p>Assign the licence in the Microsoft 365 admin centre, confirm the user can sign in, "
                  + "then close the ticket naming the plan that was assigned.</p>"
            },
            new Request
            {
                Title = "AI assistant subscription", Category = "Subscriptions",
                TemplateName = "AI-Service-Subscription",
                Tags = "ai, assistant, subscription, approval",
                Handling = "Approval: Alex Morgan → Sam Patel → Jordan Lee",
                Summary = "An AI assistant seat for a user, raised under its own ServiceDesk Plus template.",
                ContentHtml =
                    "<p>Raise this one under the <code>AI-Service-Subscription</code> template in ServiceDesk Plus.</p>"
                  + "<h3>Approval, in order</h3>"
                  + "<ol><li><strong>Alex Morgan</strong></li>"
                  + "<li><strong>Sam Patel</strong></li>"
                  + "<li><strong>Jordan Lee</strong></li></ol>"
                  + "<p>Each one goes to the next only once the one before has approved. A rejection at any step ends it "
                  + "— close the ticket with the reason given.</p>"
                  + "<h3>After approval</h3>"
                  + "<p>Provision the seat, confirm the user can sign in, and close the ticket naming who approved it.</p>"
            },
        };
        foreach (var r in requests) { r.CreatedAt = r.UpdatedAt = now; r.CreatedBy = r.UpdatedBy = "System"; }
        db.Requests.AddRange(requests);
        db.SaveChanges();
    }

    /// <summary>Seed a couple of example contacts / ownership rows (idempotent).</summary>
    public static void EnsureContacts(AppDbContext db)
    {
        if (db.Contacts.Any()) return;

        var now = DateTime.UtcNow;
        var contacts = new[]
        {
            new Contact { ServiceName = "Learning Portal", Url = "learning.example.com",
                Owners = "Jane Doe, John Roe", Category = "Web app", Notes = "Corporate LMS." },
            new Contact { ServiceName = "SCVMM", Owners = "Infrastructure Team",
                Category = "Infrastructure", Notes = "Virtualization management." },
        };
        foreach (var c in contacts) { c.CreatedAt = c.UpdatedAt = now; c.CreatedBy = c.UpdatedBy = "System"; }
        db.Contacts.AddRange(contacts);
        db.SaveChanges();
    }

    /// <summary>Create the single settings row (idempotent).</summary>
    public static void EnsureSettings(AppDbContext db)
    {
        if (db.Settings.Any()) return;
        db.Settings.Add(new AppSetting { Id = 1 });
        db.SaveChanges();
    }

    /// <summary>Seed a starter learning roadmap for a new IT team member (idempotent).
    /// A logical order of what to learn; admins tailor it in Get started → Manage.</summary>
    public static void EnsureRoadmap(AppDbContext db)
    {
        if (db.RoadmapItems.Any()) return;
        db.RoadmapItems.AddRange(
            // Foundations
            new RoadmapItem { Stage = "Foundations", SortOrder = 10, DueOffsetDays = 2, Title = "Get set up & find your way around", Description = "Sign in, change your temporary password, and skim the Knowledge Base — search, Projects, Solutions, Scripts, Tasks and Reports and Systems Owners.", Url = "/" },
            new RoadmapItem { Stage = "Foundations", SortOrder = 20, DueOffsetDays = 3, Title = "VPN & remote access", Description = "How staff connect from outside the office — requesting a VPN account, client setup, and the common connection issues.", Url = "/Solutions" },
            new RoadmapItem { Stage = "Foundations", SortOrder = 30, DueOffsetDays = 5, Title = "Active Directory basics", Description = "Users, groups and OUs — how we create, disable and manage accounts and permissions." },
            new RoadmapItem { Stage = "Foundations", SortOrder = 40, DueOffsetDays = 7, Title = "Email & Microsoft 365", Description = "Mailboxes, distribution lists, and the Outlook/365 issues you'll be asked about most.", Url = "/Solutions" },

            // Core systems
            new RoadmapItem { Stage = "Core systems", SortOrder = 50, DueOffsetDays = 10, Title = "Configuring servers", Description = "Our server standards — roles, updates, remote administration and the build checklist.", Url = "/Projects" },
            new RoadmapItem { Stage = "Core systems", SortOrder = 60, DueOffsetDays = 12, Title = "Networking, shares & printers", Description = "Shared drives, network printers and day-to-day connectivity troubleshooting.", Url = "/Solutions" },
            new RoadmapItem { Stage = "Core systems", SortOrder = 70, DueOffsetDays = 14, Title = "Backups & storage", Description = "How our backups run, where data lives (NAS/TrueNAS), and how to check a backup succeeded.", Url = "/TaskReports" },

            // Our tooling
            new RoadmapItem { Stage = "Our tooling", SortOrder = 80, DueOffsetDays = 21, Title = "Building machines (SCVMM & MDT)", Description = "How we provision and image machines with our virtualization and deployment tools.", Url = "/Projects" },
            new RoadmapItem { Stage = "Our tooling", SortOrder = 90, DueOffsetDays = 28, Title = "Assets, licenses & this Knowledge Base", Description = "Tracking hardware and licenses in Asset Manager, and documenting fixes here so the next person finds them.", Url = "/Projects" }
        );
        db.SaveChanges();
    }

    /// <summary>Seed the initial login account (idempotent) with the shared temporary password.
    /// A single bootstrap admin is created; real users are added afterwards in the app.</summary>
    public static void EnsureUsers(AppDbContext db, string seedPassword)
    {
        if (db.Users.Any()) return;

        var accounts = new (string User, string Display)[]
        {
            ("admin", "Administrator"),
        };
        var tempHash = PasswordHasher.Hash(seedPassword);
        foreach (var (user, display) in accounts)
        {
            var account = new AppUser
            {
                Username = user,
                DisplayName = display,
                PasswordHash = tempHash,
                MustChangePassword = true,
                CreatedAt = DateTime.UtcNow
            };
            account.SetCapabilities(admin: true, read: true, write: true, delete: true, mentor: true);
            db.Users.Add(account);
        }
        db.SaveChanges();
    }
}
