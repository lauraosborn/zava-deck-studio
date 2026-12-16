using ZavaDeckStudio.Core.Deck;

namespace ZavaDeckStudio.Services;

/// <summary>A ready-made brief for the demo (Ctrl+1 to Ctrl+4), one per Zava template.</summary>
public sealed record SampleBrief(
    string Label,
    string Topic,
    string Brief,
    string TemplateFile,
    int Slides,
    Audience Audience,
    DetailLevel Detail,
    NotesStyle Notes)
{
    public static IReadOnlyList<SampleBrief> All { get; } = new[]
    {
        new SampleBrief(
            "Retail store assistant",
            "Smarter stores with an on-device AI assistant",
            "Pitch to Northwind Retail's store operations leadership. Zava proposes a private AI assistant that runs on each store's own devices. "
            + "It answers staff questions from the store's guides and policies, flags stock gaps before the doors open and helps new starters learn faster. "
            + "It keeps working when the store network drops and customer data never leaves the store. "
            + "In a six-week pilot in four Zava stores, staff saved about 40 minutes per shift on admin. "
            + "Close by offering a hands-on workshop with their store leaders to shape a pilot.",
            "Zava Midnight.pptx", 10, Audience.External, DetailLevel.Balanced, NotesStyle.TalkingPoints),

        new SampleBrief(
            "Local AI discovery workshop",
            "A local AI discovery day for Contoso Clinics",
            "Proposal for Contoso Clinics' digital team. A one-day Zava workshop to find where on-device AI can help clinic staff: "
            + "summarising visit notes, drafting patient letters and answering policy questions, with patient data staying on the device. "
            + "Morning: discover three to five use cases with clinic staff. Afternoon: a hands-on build of one working prototype. "
            + "Outcome: a short list of use cases ranked by value and effort, and a prototype the team can try the next day.",
            "Zava Daylight.pptx", 8, Audience.External, DetailLevel.Light, NotesStyle.FullScript),

        new SampleBrief(
            "Field team rollout",
            "Rolling out AI PCs to our field engineers in 2027",
            "Internal update for Zava's service leadership. We are replacing the laptops of 600 field engineers with new AI PCs in three waves: "
            + "North in January, South in March and Central in May. The headline feature is an offline assistant that turns spoken job notes into work orders on site. "
            + "Owners: Priya Shah (programme), Tom Ellis (devices and imaging), Grace Okafor (training). "
            + "Risks: training time during the busy winter period and patchy rural coverage for device enrolment. "
            + "Decision needed this month: approve the wave plan and the training budget.",
            "Zava Horizon.pptx", 12, Audience.Internal, DetailLevel.Balanced, NotesStyle.TalkingPoints),

        new SampleBrief(
            "Schools device programme",
            "A circular device programme for Fabrikam Schools Trust",
            "Proposal to Fabrikam Schools Trust, a group of 14 schools. Zava offers a circular device programme: refurbished student laptops on a three-year cycle, "
            + "a take-back service that repairs, reuses or recycles every device, and a simple yearly report on devices kept in use. "
            + "Teachers get on-device AI tools that work offline in classrooms with weak Wi-Fi, and pupil data stays on the device. "
            + "Last year Zava kept 9,000 devices in use through refurbishment. Offer a pilot term in two schools and a teacher hands-on session.",
            "Zava Grove.pptx", 13, Audience.External, DetailLevel.Detailed, NotesStyle.TalkingPoints),
    };
}
