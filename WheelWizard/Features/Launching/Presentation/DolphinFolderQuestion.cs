using WheelWizard.DolphinInstaller;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.Launching.Presentation;

public static class DolphinFolderQuestion
{
    /// <summary>
    /// Offers another folder in place of one that doesn't work for Dolphin's settings and saves: it can't save there, or it is
    /// the folder of the program. Without a folder: none was found.
    /// </summary>
    public static YesNoWindow Create(IDolphinFolderService folders, string? folder, DolphinFolder other, string noText)
    {
        var (title, problem) =
            folder is null ? (t("question.dolphin_folder.not_found_title"), t("question.dolphin_folder.not_found"))
            : !folders.CanSave(folder)
                ? (t("question.dolphin_folder.cant_save_title"), $"{folder}\n\n{t("question.dolphin_folder.cant_save")}")
            : (t("question.dolphin_folder.program_title"), $"{folder}\n\n{t("question.dolphin_folder.program")}");
        var offer =
            !other.IsNew ? t("question.dolphin_folder.use_found")
            : folder is not null && folders.HasData(folder) ? t("question.dolphin_folder.make_and_copy")
            : t("question.dolphin_folder.make_new");
        return new YesNoWindow()
            .SetMainText(title)
            .SetExtraText($"{problem} {offer}\n\n{other.Path}")
            .SetButtonText(other.IsNew ? t("action.make_folder") : t("action.use_this_folder"), noText);
    }
}
