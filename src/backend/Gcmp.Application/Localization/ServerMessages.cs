using Gcmp.Configuration;
using Gcmp.Configuration.Model;

namespace Gcmp.Application.Localization;

/// <summary>
/// Platform-owned server messages (validation and errors) in the languages with interface resources.
/// Tenant-specific wording lives in tenant configuration, never here.
/// </summary>
public static class ServerMessages
{
    private static LocalizedText T(string en, string am, string om) => new() { ["en"] = en, ["am"] = am, ["om"] = om };

    private static readonly Dictionary<string, LocalizedText> Messages = new()
    {
        ["required"] = T("This field is required.", "ይህ መስክ መሞላት አለበት።", "Dirreen kun guutamuu qaba."),
        ["minLength"] = T("Enter at least {min} characters.", "ቢያንስ {min} ፊደላት ያስገቡ።", "Yoo xiqqaate qubee {min} galchaa."),
        ["maxLength"] = T("Enter no more than {max} characters.", "ከ{max} ፊደላት አይበልጥ።", "Qubee {max} hin caalchisinaa."),
        ["pattern"] = T("The value has an invalid format.", "የገባው ዋጋ ቅርጸት ትክክል አይደለም።", "Bifti gatii galchitanii sirrii miti."),
        ["min"] = T("The value must be at least {min}.", "ዋጋው ቢያንስ {min} መሆን አለበት።", "Gatiin yoo xiqqaate {min} ta'uu qaba."),
        ["max"] = T("The value must be at most {max}.", "ዋጋው ከ{max} መብለጥ የለበትም።", "Gatiin {max} caaluu hin qabu."),
        ["invalidNumber"] = T("Enter a valid number.", "ትክክለኛ ቁጥር ያስገቡ።", "Lakkoofsa sirrii galchaa."),
        ["invalidOption"] = T("Select a value from the list.", "ከዝርዝሩ ውስጥ ይምረጡ።", "Tarree keessaa filadhaa."),
        ["invalidDate"] = T("Enter a valid date.", "ትክክለኛ ቀን ያስገቡ።", "Guyyaa sirrii galchaa."),
        ["dateAfter"] = T("The date cannot be later than {date}.", "ቀኑ ከ{date} በኋላ መሆን አይችልም።", "Guyyaan {date} booda ta'uu hin danda'u."),
        ["dateBefore"] = T("The date cannot be earlier than {date}.", "ቀኑ ከ{date} በፊት መሆን አይችልም።", "Guyyaan {date} dura ta'uu hin danda'u."),
        ["minItems"] = T("Select at least {min} items.", "ቢያንስ {min} ይምረጡ።", "Yoo xiqqaate {min} filadhaa."),
        ["maxItems"] = T("Select no more than {max} items.", "ከ{max} አይበልጥ ይምረጡ።", "{max} hin caalchisiinaa filadhaa."),
        ["invalidEmail"] = T("Enter a valid email address.", "ትክክለኛ የኢሜይል አድራሻ ያስገቡ።", "Teessoo imeelii sirrii galchaa."),
        ["invalidPhone"] = T("Enter a valid phone number.", "ትክክለኛ ስልክ ቁጥር ያስገቡ።", "Lakkoofsa bilbilaa sirrii galchaa."),
        ["invalidUrl"] = T("Enter a valid web address.", "ትክክለኛ የድረ ገጽ አድራሻ ያስገቡ።", "Teessoo marsariitii sirrii galchaa."),
        ["invalidValue"] = T("The value is not valid.", "ዋጋው ትክክል አይደለም።", "Gatiin sirrii miti."),
        ["contactRequired"] = T("Provide a phone number or an email address so we can contact you.", "እንድናገኝዎ ስልክ ቁጥር ወይም ኢሜይል ያስገቡ።", "Akka isin quunnamnuuf lakkoofsa bilbilaa ykn imeelii galchaa."),
        ["invalidFile"] = T("This file type is not allowed.", "ይህ የፋይል ዓይነት አይፈቀድም።", "Gosti faayilii kanaa hin hayyamamu."),
        ["fileContent"] = T("The file content does not match its type.", "የፋይሉ ይዘት ከዓይነቱ ጋር አይዛመድም።", "Qabiyyeen faayilii gosa isaa wajjin walhin simu."),
        ["fileTooLarge"] = T("The file is larger than {max} MB.", "ፋይሉ ከ{max} ሜባ ይበልጣል።", "Faayiliin MB {max} ol."),
        ["answerRequired"] = T("Answer this question.", "ለዚህ ጥያቄ መልስ ይስጡ።", "Gaaffii kanaaf deebii kennaa."),
        ["commentRequired"] = T("A comment is required for this answer.", "ለዚህ መልስ አስተያየት ያስፈልጋል።", "Deebii kanaaf yaadni barbaachisa."),
        ["attachmentRequired"] = T("Attach the required document: {type}.", "አስፈላጊውን ሰነድ ያያይዙ፦ {type}።", "Sanada barbaachisu walitti qabsiisaa: {type}."),
        ["validationFailed"] = T("Some information needs your attention.", "አንዳንድ መረጃዎች ትኩረትዎን ይፈልጋሉ።", "Odeeffannoon tokko tokko xiyyeeffannaa keessan barbaada."),
        ["workflowStale"] = T("This case was updated by someone else. Review the latest information and try again.", "ይህ ጉዳይ በሌላ ሰው ተሻሽሏል። የቅርብ ጊዜውን መረጃ ተመልክተው እንደገና ይሞክሩ።", "Dhimmi kun nama biraatiin haaromfameera. Odeeffannoo haaraa ilaalaatii irra deebi'aa yaalaa."),
        ["actionNotAllowed"] = T("You cannot perform this action on the case in its current stage.", "በዚህ ደረጃ ይህን ተግባር ማከናወን አይችሉም።", "Sadarkaa kana irratti gocha kana raawwachuu hin dandeessan."),
        ["invalidCredentials"] = T("The user name or password is incorrect.", "የተጠቃሚ ስም ወይም የይለፍ ቃል ትክክል አይደለም።", "Maqaan fayyadamaa ykn jechi icciitii sirrii miti."),
        ["accountLocked"] = T("The account is temporarily locked. Try again later.", "መለያው ለጊዜው ተቆልፏል። ቆይተው ይሞክሩ።", "Herregni yeroof cufameera. Booda yaalaa."),
        ["trackingNotFound"] = T("No complaint matches this reference number and tracking code.", "ከዚህ የመለያ ቁጥርና የመከታተያ ኮድ ጋር የሚዛመድ ቅሬታ የለም።", "Komiin lakkoofsa eenyummaa fi koodii hordoffii kana wajjin walsimu hin jiru."),
        ["appealDeadlinePassed"] = T("The appeal deadline has passed.", "የይግባኝ የጊዜ ገደቡ አልፏል።", "Yeroon oliyyannoo darbeera."),
        ["appealNotAvailable"] = T("No further appeal level is available for this case.", "ለዚህ ጉዳይ ተጨማሪ የይግባኝ ደረጃ የለም።", "Dhimma kanaaf sadarkaan oliyyannoo dabalataa hin jiru."),
        ["panelSize"] = T("The panel must have {sizes} members including the chair.", "ፓነሉ ሰብሳቢውን ጨምሮ {sizes} አባላት ሊኖሩት ይገባል።", "Paanaaliin dura taa'aa dabalatee miseensota {sizes} qabaachuu qaba."),
        ["panelChairMember"] = T("The chair cannot also be selected as a member.", "ሰብሳቢው አባል ሆኖ ሊመረጥ አይችልም።", "Dura taa'aan miseensa ta'ee filatamuu hin danda'u."),
        ["passwordPolicy"] = T("The password does not meet the password policy.", "የይለፍ ቃሉ መመሪያውን አያሟላም።", "Jechi icciitii qajeelfama hin guutu."),

        ["yes"] = T("Yes", "አዎ", "Eeyyee"),
        ["no"] = T("No", "አይ", "Lakki"),
        ["na"] = T("Not applicable", "አይመለከትም", "Hin ilaallatu"),
        ["anonymous"] = T("Anonymous", "ስም-አልባ", "Maqaa malee"),
        ["complainantActor"] = T("Complainant", "ቅሬታ አቅራቢ", "Komataa"),
        ["systemActor"] = T("System", "ሥርዓቱ", "Sirna"),
        ["panelVoteTask"] = T("Declare conflicts of interest and vote", "የጥቅም ግጭት ያሳውቁና ድምፅ ይስጡ", "Walitti bu'iinsa fedhii beeksisaatii sagalee kennaa"),
        ["noMajority"] = T("No majority reached", "አብላጫ ድምፅ አልተገኘም", "Sagaleen caalmaa hin argamne"),
        ["event.submission"] = T("Complaint submitted", "ቅሬታ ቀረበ", "Komiin dhiyaate"),
        ["event.evidence"] = T("Evidence uploaded", "ማስረጃ ተያያዘ", "Ragaan olkaa'ame"),
        ["event.complainant-response"] = T("Information received from the complainant", "ከቅሬታ አቅራቢው መረጃ ደረሰ", "Odeeffannoon komataa irraa argame"),
        ["event.panel.no-conflict"] = T("Panel member declared no conflict of interest", "የፓነል አባል የጥቅም ግጭት እንደሌለ አሳወቀ", "Miseensi paanaalii walitti bu'iinsi fedhii akka hin jirre beeksise"),
        ["event.panel.conflict-declared"] = T("Panel member declared a conflict of interest", "የፓነል አባል የጥቅም ግጭት አሳወቀ", "Miseensi paanaalii walitti bu'iinsa fedhii beeksise"),
        ["event.panel.vote-recorded"] = T("Panel vote recorded", "የፓነል ድምፅ ተመዘገበ", "Sagaleen paanaalii galmaa'e"),
        ["event.panel.concluded"] = T("Panel concluded", "ፓነሉ ተጠናቀቀ", "Paanaaliin xumurame"),
        ["col.referenceNumber"] = T("Reference", "መለያ ቁጥር", "Lakkoofsa eenyummaa"),
        ["col.subject"] = T("Subject", "ርዕስ", "Mata duree"),
        ["col.complaintType"] = T("Type", "ዓይነት", "Gosa"),
        ["col.category"] = T("Category", "ዘርፍ", "Ramaddii"),
        ["col.status"] = T("Status", "ሁኔታ", "Haala"),
        ["col.priority"] = T("Priority", "ቅድሚያ", "Dursa"),
        ["col.unit"] = T("Unit", "የሥራ ክፍል", "Kutaa"),
        ["col.assignedTo"] = T("Assigned to", "የተመደበለት", "Kan ramadame"),
        ["col.submittedAt"] = T("Submitted", "የቀረበበት", "Kan dhiyaate"),
        ["col.dueAt"] = T("Due", "የጊዜ ገደብ", "Yeroo xumuraa"),
        ["col.overdue"] = T("Overdue", "ጊዜው ያለፈ", "Yeroon darbe"),
        ["col.closed"] = T("Closed", "የተዘጉ", "Kan cufaman"),
        ["col.avgDays"] = T("Average days to close", "አማካይ የመዝጊያ ቀናት", "Giddugaleessa guyyoota cufuu"),
        ["col.resolutionRate"] = T("Resolution rate", "የመፍትሔ መጠን", "Sadarkaa furmaataa"),
        ["col.level"] = T("Level", "ደረጃ", "Sadarkaa"),
        ["col.task"] = T("Task", "ተግባር", "Hojii"),
        ["col.assignedAt"] = T("Assigned", "የተመደበበት", "Kan ramadame"),
        ["col.user"] = T("User", "ተጠቃሚ", "Fayyadamaa"),
        ["col.userName"] = T("User name", "የተጠቃሚ ስም", "Maqaa fayyadamaa"),
        ["col.fullName"] = T("Full name", "ሙሉ ስም", "Maqaa guutuu"),
        ["col.roles"] = T("Roles", "ሚናዎች", "Gaheewwan"),
        ["col.active"] = T("Active", "ንቁ", "Hojii irra"),
        ["col.email"] = T("Email", "ኢሜይል", "Imeelii"),
        ["col.at"] = T("Date and time", "ቀንና ሰዓት", "Guyyaa fi sa'aatii"),
        ["col.action"] = T("Action", "ድርጊት", "Gocha"),
        ["col.entity"] = T("Record", "መዝገብ", "Galmee"),
        ["col.details"] = T("Details", "ዝርዝር", "Bal'ina"),
        ["export.generatedAt"] = T("Generated", "የተዘጋጀበት", "Kan qophaa'e"),
        ["export.generatedBy"] = T("Generated by", "ያዘጋጀው", "Kan qopheesse"),
        ["export.records"] = T("Records", "መዛግብት", "Galmeewwan"),
        ["export.filters"] = T("Filters", "ማጣሪያዎች", "Calaltuuwwan"),
        ["export.complaints"] = T("Complaints", "ቅሬታዎች", "Komiiwwan"),
        ["export.tasks"] = T("Tasks", "ተግባራት", "Hojiiwwan"),
        ["export.users"] = T("Users", "ተጠቃሚዎች", "Fayyadamtoota"),
        ["export.audit"] = T("Audit trail", "የኦዲት መዝገብ", "Galmee odiitii"),
        ["duplicateUserName"] = T("This user name is already in use.", "ይህ የተጠቃሚ ስም ቀድሞ ተይዟል።", "Maqaan fayyadamaa kun duraan qabameera."),

        ["roleCodePattern"] = T("Use 3 to 50 lowercase letters, digits or hyphens, starting with a letter.", "ከ3 እስከ 50 የሚደርሱ ትናንሽ የእንግሊዝኛ ፊደላት፣ ቁጥሮች ወይም ሰረዞች ይጠቀሙ፤ በፊደል ይጀምሩ።", "Qubee xixiqqaa, lakkoofsa ykn sararaa 3 hanga 50 fayyadamaa; qubeedhaan jalqabaa."),
        ["duplicateRoleCode"] = T("Another role already uses this code.", "ይህ ኮድ በሌላ ሚና ተይዟል።", "Koodiin kun gahee biraatiin qabameera."),
        ["duplicateRoleName"] = T("Another role already has this name.", "ይህ ስም ያለው ሌላ ሚና አለ።", "Gaheen biraa maqaa kana qaba."),
        ["roleCodeFixed"] = T("The code of a role cannot be changed.", "የሚና ኮድ ሊቀየር አይችልም።", "Koodiin gahee jijjiiramuu hin danda'u."),
        ["permissionsRequired"] = T("Select at least one permission.", "ቢያንስ አንድ ፈቃድ ይምረጡ።", "Yoo xiqqaate hayyama tokko filadhaa."),
        ["roleSelfLockout"] = T("This change would remove your own access to role management.", "ይህ ለውጥ ሚናዎችን የማስተዳደር የራስዎን መብት ያስወግዳል።", "Jijjiiramni kun mirga gaheewwan bulchuu kan mataa keessanii ni balleessa."),
        ["systemRoleDeactivate"] = T("Roles used by the workflow cannot be deactivated.", "በሥራ ሂደቱ ጥቅም ላይ የሚውሉ ሚናዎች ሊሰናከሉ አይችሉም።", "Gaheewwan adeemsa hojiitiin itti fayyadaman dhaabbachuu hin danda'an."),
        ["roleStale"] = T("This role was changed by someone else. Reload it and try again.", "ይህ ሚና በሌላ ሰው ተቀይሯል። እንደገና ጭነው ይሞክሩ።", "Gaheen kun nama biraatiin jijjiirameera. Irra deebi'aa fe'aatii yaalaa."),
        ["export.roles"] = T("Roles", "ሚናዎች", "Gaheewwan"),
        ["col.role"] = T("Role", "ሚና", "Gahee"),
        ["col.code"] = T("Code", "ኮድ", "Koodii"),
        ["col.scope"] = T("Case access", "የጉዳይ መዳረሻ", "Argannoo dhimmaa"),
        ["col.roleType"] = T("Type", "ዓይነት", "Gosa"),
        ["col.permissionCount"] = T("Permissions", "ፈቃዶች", "Hayyamoota"),
        ["col.userCount"] = T("Users", "ተጠቃሚዎች", "Fayyadamtoota"),
        ["roleType.system"] = T("System", "የሥርዓት", "Kan sirnaa"),
        ["roleType.custom"] = T("Custom", "በተጠቃሚ የተፈጠረ", "Kan fayyadamaan uume"),
        ["roleScope.assigned"] = T("Assigned cases only", "የተመደቡ ጉዳዮች ብቻ", "Dhimmoota ramadaman qofa"),
        ["roleScope.unit"] = T("Own unit and its sub-units", "የራስ የሥራ ክፍልና ንዑሳን ክፍሎቹ", "Kutaa ofii fi kutaalee isaa jalaa"),
        ["roleScope.tenant"] = T("Whole institution", "መላው ተቋም", "Dhaabbata guutuu"),
        ["roleScope.own"] = T("Own records only", "የራስ መዛግብት ብቻ", "Galmee ofii qofa")
    };

    public static string Get(string key, IReadOnlyList<string> chain, IReadOnlyDictionary<string, object?>? args = null)
    {
        var text = Messages.TryGetValue(key, out var t) ? LocalizedTextResolver.Resolve(t, chain) : key;
        if (args is null) return text;
        foreach (var (name, value) in args) text = text.Replace("{" + name + "}", value?.ToString());
        return text;
    }
}
