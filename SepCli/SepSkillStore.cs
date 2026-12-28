using System.Collections.Generic;
using RevitSep.Protocol;

namespace SepCli
{
    public static class SepSkillStore
    {
        public static List<SepSkillInfo> ListSkills(bool includeDisabled = false)
            => SepSkillManager.ListCatalogSkills(onlyEnabled: !includeDisabled);

        public static string ReadSkillFile(string skillName, string relativePath = null)
            => SepSkillManager.ReadSkillFile(skillName, relativePath);
    }
}
