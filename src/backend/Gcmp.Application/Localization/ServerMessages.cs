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
        ["col.ratings"] = T("Ratings", "የተሰጡ ደረጃዎች", "Sadarkaalee kennaman"),
        ["col.avgIntakeRating"] = T("Average rating of the intake", "የአቀባበል አማካይ ደረጃ", "Giddugaleessa sadarkaa simannaa"),
        ["col.avgDecisionRating"] = T("Average rating of the decision", "የውሳኔ አማካይ ደረጃ", "Giddugaleessa sadarkaa murtii"),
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
        ["roleScope.own"] = T("Own records only", "የራስ መዛግብት ብቻ", "Galmee ofii qofa"),

        // two-step verification
        ["mfa.invalidCode"] = T("The code is not correct or has expired.", "ኮዱ ትክክል አይደለም ወይም ጊዜው አልፏል።", "Koodiin sirrii miti ykn yeroon isaa darbeera."),
        ["mfa.challengeExpired"] = T("The sign-in step has expired. Sign in again.", "የመግቢያ ደረጃው ጊዜ አልፏል። እንደገና ይግቡ።", "Sadarkaan seensaa yeroon isaa darbeera. Irra deebi'aa seenaa."),
        ["mfa.methodUnavailable"] = T("This verification method is not available for your account.", "ይህ የማረጋገጫ ዘዴ ለመለያዎ አይገኝም።", "Malli mirkaneessaa kun herrega keessaniif hin argamu."),
        ["mfa.sendFailed"] = T("The code could not be sent. Try another method or contact your administrator.", "ኮዱ ሊላክ አልቻለም። ሌላ ዘዴ ይሞክሩ ወይም አስተዳዳሪዎን ያነጋግሩ።", "Koodiin erguu hin dandeenye. Mala biraa yaalaa ykn bulchaa keessan qunnamaa."),
        ["mfa.sendTooSoon"] = T("A code was sent less than a minute ago. Check your messages or try again shortly.", "ከአንድ ደቂቃ ባነሰ ጊዜ በፊት ኮድ ተልኳል። መልእክቶችዎን ይመልከቱ ወይም ትንሽ ቆይተው ይሞክሩ።", "Koodiin daqiiqaa tokko gadi dura ergameera. Ergaawwan keessan ilaalaa ykn yeroo muraasa booda yaalaa."),
        ["mfa.required"] = T("Your administrator requires two-step verification for your account, so it cannot be switched off.", "አስተዳዳሪዎ ለመለያዎ ባለሁለት ደረጃ ማረጋገጫ ስለሚፈልግ ሊጠፋ አይችልም።", "Bulchaan keessan herrega keessaniif mirkaneessa sadarkaa lamaa waan barbaaduuf dhaamsuu hin danda'amu."),
        ["mfa.notEnabled"] = T("Two-step verification is not switched on.", "ባለሁለት ደረጃ ማረጋገጫ አልበራም።", "Mirkaneessi sadarkaa lamaa hin banamne."),
        ["mfa.alreadyEnabled"] = T("Two-step verification is already switched on.", "ባለሁለት ደረጃ ማረጋገጫ ቀድሞ በርቷል።", "Mirkaneessi sadarkaa lamaa duraan banameera."),
        ["mfa.noSetup"] = T("Start the set-up again.", "ማዘጋጀቱን እንደገና ይጀምሩ።", "Qindeessuu irra deebi'aa jalqabaa."),
        ["mfa.codeSms"] = T("{code} is your sign-in code for {institution}. It expires in {minutes} minutes. Do not share it.", "{code} ለ{institution} የመግቢያ ኮድዎ ነው። በ{minutes} ደቂቃ ውስጥ ጊዜው ያልፋል። ለማንም አያጋሩ።", "{code} koodii seensaa {institution} keessanii ti. Daqiiqaa {minutes} keessatti yeroon isaa darba. Nama biraaf hin qoodinaa."),
        ["mfa.codeEmailSubject"] = T("Your sign-in code", "የመግቢያ ኮድዎ", "Koodii seensaa keessan"),
        ["mfa.codeEmailBody"] = T("Your sign-in code for {institution} is {code}.\n\nIt expires in {minutes} minutes. If you did not try to sign in, change your password and tell your administrator.", "ለ{institution} የመግቢያ ኮድዎ {code} ነው።\n\nበ{minutes} ደቂቃ ውስጥ ጊዜው ያልፋል። ለመግባት ካልሞከሩ የይለፍ ቃልዎን ይቀይሩ፤ ለአስተዳዳሪዎም ያሳውቁ።", "Koodiin seensaa {institution} keessanii {code} dha.\n\nDaqiiqaa {minutes} keessatti yeroon isaa darba. Yoo seenuu hin yaalin, jecha icciitii keessan jijjiiraatii bulchaa keessanitti himaa."),

        // citizen accounts and one-time codes
        ["otp.codeSms"] = T("{code} is your verification code for {institution}. It expires in {minutes} minutes.", "{code} ለ{institution} የማረጋገጫ ኮድዎ ነው። በ{minutes} ደቂቃ ውስጥ ጊዜው ያልፋል።", "{code} koodii mirkaneessaa {institution} keessanii ti. Daqiiqaa {minutes} keessatti yeroon isaa darba."),
        ["otp.codeEmailSubject"] = T("Your verification code", "የማረጋገጫ ኮድዎ", "Koodii mirkaneessaa keessan"),
        ["otp.codeEmailBody"] = T("Your verification code for {institution} is {code}.\n\nIt expires in {minutes} minutes. If you did not request it, you can ignore this message.", "ለ{institution} የማረጋገጫ ኮድዎ {code} ነው።\n\nበ{minutes} ደቂቃ ውስጥ ጊዜው ያልፋል። ካልጠየቁት ይህን መልእክት ችላ ማለት ይችላሉ።", "Koodiin mirkaneessaa {institution} keessanii {code} dha.\n\nDaqiiqaa {minutes} keessatti yeroon isaa darba. Yoo isin hin gaafatin, ergaa kana dhiisuu dandeessu."),
        ["citizen.disabled"] = T("Online accounts are not available for this institution.", "ለዚህ ተቋም የመስመር ላይ መለያዎች አይገኙም።", "Dhaabbata kanaaf herregni toora interneetii hin jiru."),
        ["citizen.contactRequired"] = T("Enter a valid email address or phone number.", "ትክክለኛ የኢሜይል አድራሻ ወይም ስልክ ቁጥር ያስገቡ።", "Teessoo imeelii ykn lakkoofsa bilbilaa sirrii galchaa."),

        // records management
        ["legalHold.disabled"] = T("Legal holds are not enabled for this institution.", "ለዚህ ተቋም ሕጋዊ እገዳ አልተፈቀደም።", "Dhaabbata kanaaf dhorkaan seeraa hin hayyamamne."),
        ["legalHold.already"] = T("The complaint is already under legal hold.", "ቅሬታው ቀድሞ በሕጋዊ እገዳ ሥር ነው።", "Komiin kun duraan dhorkaa seeraa jala jira."),
        ["legalHold.none"] = T("The complaint is not under legal hold.", "ቅሬታው በሕጋዊ እገዳ ሥር አይደለም።", "Komiin kun dhorkaa seeraa jala hin jiru."),
        ["disposal.notPending"] = T("Only pending disposal requests can be decided.", "ውሳኔ ሊሰጥባቸው የሚችሉት በመጠባበቅ ላይ ያሉ የማስወገድ ጥያቄዎች ብቻ ናቸው።", "Gaaffiiwwan balleessuu eeggachaa jiran qofatu murtaa'uu danda'a."),
        ["disposal.onHold"] = T("The complaint is under legal hold and cannot be disposed of.", "ቅሬታው በሕጋዊ እገዳ ሥር ስለሆነ ሊወገድ አይችልም።", "Komiin kun dhorkaa seeraa jala waan jiruuf balleeffamuu hin danda'u."),
        ["complaint.disposed"] = T("The personal data of this complaint was removed at the end of its retention period.", "የዚህ ቅሬታ የግል መረጃ የማቆያ ጊዜው ሲያበቃ ተወግዷል።", "Odeeffannoon dhuunfaa komii kanaa yeroon kuusaa isaa yommuu xumuramu haqameera."),

        // documents
        ["document.templateUnknown"] = T("Select a document from the list.", "ከዝርዝሩ ውስጥ ሰነድ ይምረጡ።", "Tarree keessaa sanada filadhaa."),
        ["document.revoked"] = T("The document has already been revoked.", "ሰነዱ ቀድሞ ተሰርዟል።", "Sanadni kun duraan haqameera."),
        ["document.verifyAt"] = T("Verify this document at", "ይህን ሰነድ እዚህ ያረጋግጡ፦", "Sanada kana asitti mirkaneessaa:"),
        ["document.reasonRequired"] = T("Give the reason for revoking the document.", "ሰነዱ የሚሰረዝበትን ምክንያት ይጻፉ።", "Sababa sanadni itti haqamu barreessaa."),

        // evidence copies
        ["evidence.copyUnsupported"] = T("A watermarked copy can be made only of PDF, JPEG and PNG files.", "የውሃ ምልክት ያለበት ቅጂ ሊዘጋጅ የሚችለው ለPDF፣ JPEG እና PNG ፋይሎች ብቻ ነው።", "Garagalchi mallattoo bishaanii qabu faayiloota PDF, JPEG fi PNG qofaaf qophaa'a."),
        ["evidence.copyFailed"] = T("A watermarked copy of this file could not be produced.", "የዚህ ፋይል የውሃ ምልክት ያለበት ቅጂ ሊዘጋጅ አልቻለም።", "Garagalchi mallattoo bishaanii faayila kanaa qophaa'uu hin dandeenye."),
        ["evidence.purged"] = T("The file was deleted at the end of its retention period.", "ፋይሉ የማቆያ ጊዜው ሲያበቃ ተሰርዟል።", "Faayilli yeroon kuusaa isaa yommuu xumuramu haqameera."),

        // notification delivery log
        ["delivery.notRetryable"] = T("Only failed messages can be sent again.", "እንደገና ሊላኩ የሚችሉት ያልተሳኩ መልእክቶች ብቻ ናቸው።", "Ergaawwan hin milkoofne qofatu irra deebi'ee ergamuu danda'a."),

        // platform administration (tenants, integrations)
        ["tenant.idPattern"] = T("Use 3–41 lowercase letters, digits or '-', starting with a letter.", "በፊደል የሚጀምሩ ከ3 እስከ 41 የሚደርሱ ትናንሽ የእንግሊዝኛ ፊደላት፣ ቁጥሮች ወይም '-' ይጠቀሙ።", "Qubee xixiqqaa, lakkoofsa ykn '-' 3 hanga 41, qubeedhaan jalqabu fayyadamaa."),
        ["tenant.idDuplicate"] = T("This tenant identifier is already in use.", "ይህ የተቋም መለያ ቀድሞ ጥቅም ላይ ውሏል።", "Eenyummaan dhaabbataa kun duraan itti fayyadamameera."),
        ["tenant.nameRequired"] = T("Enter the institution name (3–200 characters).", "የተቋሙን ስም ያስገቡ (ከ3 እስከ 200 ፊደላት)።", "Maqaa dhaabbataa galchaa (qubee 3 hanga 200)."),
        ["tenant.connectionUnknown"] = T("Select a connection string that is configured in secure configuration.", "በደህንነቱ የተጠበቀ ውቅረት ውስጥ የተዘጋጀ የግንኙነት ሕብረቁምፊ ይምረጡ።", "Toora walqunnamtii qindaa'ina nageenyaa keessatti qindaa'e filadhaa."),
        ["tenant.templateUnknown"] = T("Select a configuration template.", "የውቅረት አብነት ይምረጡ።", "Unka qindaa'inaa filadhaa."),
        ["tenant.adminUserPattern"] = T("Use 3–50 lowercase letters, digits, '.', '_' or '-'.", "ከ3 እስከ 50 የሚደርሱ ትናንሽ ፊደላት፣ ቁጥሮች፣ '.'፣ '_' ወይም '-' ይጠቀሙ።", "Qubee xixiqqaa, lakkoofsa, '.', '_' ykn '-' 3 hanga 50 fayyadamaa."),
        ["passwordPolicyIssues"] = T("The password needs {issues}.", "የይለፍ ቃሉ {issues} ያስፈልገዋል።", "Jechi icciitii {issues} barbaada."),
        ["range"] = T("Enter a whole number between {min} and {max}.", "ከ{min} እስከ {max} ያለ ሙሉ ቁጥር ያስገቡ።", "Lakkoofsa guutuu {min} fi {max} gidduu jiru galchaa."),
        ["integration.countryCode"] = T("Enter the country calling code without '+', for example 251.", "የአገር መደወያ ኮዱን ያለ '+' ያስገቡ፤ ለምሳሌ 251።", "Koodii bilbilaa biyyaa '+' malee galchaa, fakkeenyaaf 251."),
        ["integration.templatePlaceholders"] = T("The request must contain {to} (or {toDigits}) and {message}.", "ጥያቄው {to} (ወይም {toDigits}) እና {message} መያዝ አለበት።", "Gaaffiin {to} (ykn {toDigits}) fi {message} qabaachuu qaba."),
        ["integration.notConfigured"] = T("Save the settings before testing them.", "ቅንብሮቹን ከመሞከርዎ በፊት ያስቀምጡ።", "Osoo hin yaalin dura qindaa'ina olkaa'aa."),

        // applications: uploads, contact rules, tiers, drafts and ratings
        ["tooManyFiles"] = T("Attach no more than {max} files here.", "እዚህ ከ{max} ፋይሎች በላይ አያያይዙ።", "Asitti faayilii {max} ol hin qabsiisinaa."),
        ["uploadExpired"] = T("This file is no longer available. Upload it again.", "ይህ ፋይል ከአሁን በኋላ አይገኝም። እንደገና ይጫኑት።", "Faayilli kun kana booda hin argamu. Irra deebi'aa olkaa'aa."),
        ["uploadLimit"] = T("The maximum number of files has been reached.", "የሚፈቀደው የፋይሎች ብዛት ተሟልቷል።", "Baay'inni faayiloota hayyamame guuteera."),
        ["uploadClosed"] = T("Documents can no longer be added to this case.", "ለዚህ ጉዳይ ከአሁን በኋላ ሰነድ ማያያዝ አይቻልም።", "Dhimma kanaaf kana booda sanada dabaluun hin danda'amu."),
        ["phoneRequired"] = T("Enter a phone number so we can contact you.", "እንድናገኝዎ ስልክ ቁጥር ያስገቡ።", "Akka isin quunnamnuuf lakkoofsa bilbilaa galchaa."),
        ["emailRequired"] = T("Enter an email address so we can contact you.", "እንድናገኝዎ የኢሜይል አድራሻ ያስገቡ።", "Akka isin quunnamnuuf teessoo imeelii galchaa."),
        ["escalation.notAvailable"] = T("This case cannot be taken to the next level.", "ይህ ጉዳይ ወደ ቀጣዩ ደረጃ ሊቀርብ አይችልም።", "Dhimmi kun gara sadarkaa itti aanutti dhiyaachuu hin danda'u."),
        ["escalation.noDecision"] = T("A written decision must be issued before the case can be taken to the next level.", "ጉዳዩ ወደ ቀጣዩ ደረጃ ከመቅረቡ በፊት የጽሑፍ ውሳኔ መሰጠት አለበት።", "Dhimmichi gara sadarkaa itti aanutti osoo hin dhiyaatin dura murtiin barreeffamaa kennamuu qaba."),
        ["escalation.deadline"] = T("The time limit for taking this decision to the next level has passed.", "ይህን ውሳኔ ወደ ቀጣዩ ደረጃ የማቅረቢያ ጊዜ አልፏል።", "Yeroon murtii kana gara sadarkaa itti aanutti dhiyeessuu darbeera."),
        ["escalation.done"] = T("This case has already been taken to the next level.", "ይህ ጉዳይ ቀድሞ ወደ ቀጣዩ ደረጃ ቀርቧል።", "Dhimmi kun duraan gara sadarkaa itti aanutti dhiyaateera."),
        ["escalation.wrongService"] = T("Apply for the next-level service of this case.", "ለዚህ ጉዳይ የቀጣዩን ደረጃ አገልግሎት ይምረጡ።", "Dhimma kanaaf tajaajila sadarkaa itti aanu filadhaa."),
        ["draft.notFound"] = T("No saved draft matches this number and code, or it has expired.", "ከዚህ ቁጥርና ኮድ ጋር የሚዛመድ የተቀመጠ ረቂቅ የለም፤ ወይም ጊዜው አልፏል።", "Wanti olkaa'ame lakkoofsa fi koodii kana wajjin walsimu hin jiru, ykn yeroon isaa darbeera."),
        ["draft.tooLarge"] = T("The draft is too large to save.", "ረቂቁ ለማስቀመጥ በጣም ትልቅ ነው።", "Barreeffamni kun olkaa'uuf baay'ee guddaa dha."),
        ["draft.codeSms"] = T("Your saved application at {institution}: draft {number}, resume code {code}. It is kept until {expires}.", "በ{institution} ያስቀመጡት ማመልከቻ፦ ረቂቅ {number}፣ የመቀጠያ ኮድ {code}። እስከ {expires} ይቆያል።", "Iyyannoo {institution} irratti olkaa'attan: lakkoofsa {number}, koodii itti fufiinsaa {code}. Hanga {expires} ni tura."),
        ["draft.codeEmailSubject"] = T("Your saved application", "ያስቀመጡት ማመልከቻ", "Iyyannoo olkaa'attan"),
        ["draft.codeEmailBody"] = T("You saved an application at {institution}.\n\nDraft number: {number}\nResume code: {code}\n\nUse both to continue where you left off. The draft is kept until {expires}.", "በ{institution} ማመልከቻ አስቀምጠዋል።\n\nየረቂቅ ቁጥር፦ {number}\nየመቀጠያ ኮድ፦ {code}\n\nካቆሙበት ለመቀጠል ሁለቱንም ይጠቀሙ። ረቂቁ እስከ {expires} ይቆያል።", "Iyyannoo {institution} irratti olkaa'attaniittu.\n\nLakkoofsa: {number}\nKoodii itti fufiinsaa: {code}\n\nBakka dhaabdan irraa itti fufuuf lamaanuu fayyadamaa. Hanga {expires} ni tura."),
        ["rating.invalid"] = T("Choose between 1 and 5 stars.", "ከ1 እስከ 5 ኮከቦች ይምረጡ።", "Urjii 1 hanga 5 filadhaa."),
        ["rating.notYet"] = T("You can rate the decision once it has been issued.", "ውሳኔው ከተሰጠ በኋላ ደረጃ መስጠት ይችላሉ።", "Erga murtiin kennamee booda sadarkaa kennuu dandeessu."),
        ["appeal.decisionType"] = T("This decision type cannot be used at this appeal level.", "ይህ የውሳኔ ዓይነት በዚህ የይግባኝ ደረጃ ጥቅም ላይ ሊውል አይችልም።", "Gosti murtii kun sadarkaa oliyyannoo kana irratti hin fayyadamu."),
        ["appeal.authority"] = T("Only the review authority of this appeal level can decide it.", "በዚህ የይግባኝ ደረጃ ውሳኔ መስጠት የሚችለው ሰሚው አካል ብቻ ነው።", "Sadarkaa oliyyannoo kanaa irratti qaama dhagahu qofatu murteessuu danda'a."),
        ["appeal.attachments"] = T("Attach the required document before filing the appeal: {type}.", "ይግባኙን ከማቅረብዎ በፊት አስፈላጊውን ሰነድ ያያይዙ፦ {type}።", "Osoo oliyyannoo hin dhiyeessin dura sanada barbaachisu qabsiisaa: {type}."),
        ["event.escalated"] = T("Taken to the next level", "ወደ ቀጣዩ ደረጃ ቀረበ", "Gara sadarkaa itti aanutti dhiyaate"),
        ["event.rated"] = T("Service rated", "ለአገልግሎቱ ደረጃ ተሰጠ", "Tajaajilaaf sadarkaan kenname"),
        ["parentDecisionFile"] = T("Decision of {reference}", "የ{reference} ውሳኔ", "Murtii {reference}")
    };

    /// <summary>
    /// Adds a language from a translation file (configuration/platform/server-translations/&lt;lang&gt;.json, keys like
    /// "messages.required", "reportColumns.reference"). Only keys this class owns are applied; returns how many were applied.
    /// </summary>
    public static int AddLanguage(string language, IReadOnlyDictionary<string, string> texts)
    {
        var applied = 0;
        // Workbook ids map onto message keys: messages.x → x, caseHistory.x → event.x, reportColumns.x → col.x, exportHeadings.x → export.x.
        (string Prefix, string Key)[] map = [("messages.", ""), ("caseHistory.", "event."), ("reportColumns.", "col."), ("exportHeadings.", "export.")];
        foreach (var (id, text) in texts)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            foreach (var (prefix, keyPrefix) in map)
                if (id.StartsWith(prefix, StringComparison.Ordinal) && Messages.TryGetValue(keyPrefix + id[prefix.Length..], out var localized))
                {
                    localized[language] = text;
                    applied++;
                    break;
                }
        }
        return applied;
    }

    /// <summary>The language chain for a request outside a tenant (platform administration).</summary>
    public static string[] Chain(string? requested) => requested is { Length: > 0 } r ? [r, "en"] : ["en"];

    public static string Get(string key, IReadOnlyList<string> chain, IReadOnlyDictionary<string, object?>? args = null)
    {
        var text = Messages.TryGetValue(key, out var t) ? LocalizedTextResolver.Resolve(t, chain) : key;
        if (args is null) return text;
        foreach (var (name, value) in args) text = text.Replace("{" + name + "}", value?.ToString());
        return text;
    }
}
