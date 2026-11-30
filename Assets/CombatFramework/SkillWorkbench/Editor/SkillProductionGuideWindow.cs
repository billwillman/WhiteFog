using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SoftKitty
{
    internal sealed class SkillProductionGuideWindow : EditorWindow
    {
        internal static void Open()
        {
            var window = GetWindow<SkillProductionGuideWindow>(true, "角色与技能制作流程");
            window.minSize = new Vector2(460, 360);
        }

        public void CreateGUI()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            rootVisualElement.Add(scroll);
            var content = scroll.contentContainer;
            content.style.maxWidth = 780;
            content.style.paddingLeft = content.style.paddingRight = 16;
            content.style.paddingTop = 12;
            content.style.paddingBottom = 16;

            var formulaShortcut = new Button { text = "跳到伤害公式制作与 C# 生成说明" };
            content.Add(formulaShortcut);

            AddStep(content, "设置本工程的技能目录", "工作台顶部 → 游戏技能路径总配置",
                "空工程先点「Tools → 技能工作台 → 一键搭建技能环境」，自动绑定数据库、标签库、默认选目标规则、伤害流程和试放场景。\n" +
                "需要手动指定内容目录时，点「新建配置」并保存到游戏内容目录。点「查看配置」可选择单位标签库，并可分别设置各目录、战斗数据库和试放场景。点字段右侧的「？」查看填法。要绑定或替换整份配置，把配置资产拖到工作台顶部引用框，也可点框右侧的小圆圈选择。");
            AddStep(content, "1. 美术交付角色", "Project 窗口",
                "导入模型、材质、骨骼和动作，制作角色 Prefab，配好 Animator 并试播攻击动作。需要从剑尖或手掌发射特效时，把挂点名称交给技能制作者。");
            AddStep(content, "2. 登记角色并绑定 MCC 实体", "Project 窗口右键 → Create → Soft Kitty → 技能库角色",
                "新建角色资产，命名并在 Inspector 选择阵营。回到工作台「角色属性」，选择同一阵营和角色。敌方角色可把美术 Prefab 拖入「敌位预览模型」。\n" +
                "在「MCC 实体 UID」选择已有实体。要创建独立实体，保持「未绑定」，填写唯一的「新实体 UID」，点「创建实体并绑定」。");
            AddStep(content, "3. 填角色战斗数值", "角色属性 · 全局属性定义",
                "在「角色属性」填写攻击 atk、防御 def、生命上限 hp 和当前生命 chp。例如角色满血出场且生命上限为 100，就把 hp 和 chp 都填成 100。需要新的属性字段时，先在「全局属性定义」创建，再回「角色属性」点「添加属性」。");
            AddStep(content, "4. 给角色创建技能并安排动作", "技能编辑 → 技能库 → 选择阵营和角色 → 新建技能",
                "选「空白技能」并保存，工作台会填好「所属角色」。沿用已有招式时，可在对应角色下打开已有技能，点「复制技能」编辑副本。单独建图的入口是 Project 窗口右键 → Create → Soft Kitty → 技能图。\n" +
                "在时间轴点「添加动作 → 播放角色动画」，选择 Animator State 或 Animation Clip。找到抬手、挥剑等实际出手时刻，用它安排下一步的发射或直接结算。");
            AddStep(content, "5. 制作并发射投射物（飞剑、火球等）", "Project 窗口右键 → Create → Soft Kitty → 投射物配置",
                "在 Project 选好保存目录，新建配置并命名（例如「飞剑」）。选中它，在 Inspector 填飞行特效 Prefab、发射挂点、初速度和命中盒，按需设置拖尾。已有合适的配置可直接复用。\n" +
                "回到技能时间轴，在出手时刻点「添加动作 → 产生投射物」，把「飞剑」资产拖入节点的「投射物配置」。也可在节点点「新建投射物配置」，保存后会自动绑定。\n" +
                "「打开投射物 Asset」修改共用配置；只改本次发射就点字段旁的「复写」，需要复用改后的版本时点「另存投射物配置」。\n" +
                "如果要做 MCC 原版的场景伤害对象，在 Hierarchy 空白处右键 → Soft Kitty → Create Damage Object，再到 CombatDamage → Projectile 选择驱动方式。");
            AddStep(content, "6. 连接命中并配置伤害", "技能编辑 → 绑定投射物配置 → 添加动作 · 投射物接触受击体时 → 分段命中与公式结算",
                "在飞剑的命中口添加结算动作，命中方式选「直接结算」。飞剑碰到谁，就对谁结算。近战招式可以在时间轴出手时刻直接添加这个动作。\n" +
                "若想用一个节点完成发射和结算，直接在时间轴添加「分段命中与公式结算」，命中方式选「产生投射物」，绑定投射物配置即可。两种接法选一种，以免重复发射。\n" +
                "在结算动作的「流程资产」选择本招使用的伤害流程。按技能等级取值时，再绑定「技能等级表」。需要新建流程或等级表时，可在 Project 窗口右键 → Create → Soft Kitty 下选「技能伤害流程」或「技能等级表」。");
            var formulaStart = AddStep(content, "6.1 从零制作总伤害公式", "公式与数值 → 新建数值公式",
                "保存公式资产，点「用原生节点树编辑连线」。要做「施法者攻击 × 技能倍率 + 固定加值」，先添加属性变量，接入施法者实体并选攻击属性。再添加两个动态变量，分别填 level.ratio 和 level.flat。\n" +
                "把攻击属性和 level.ratio 接到「乘法」的两个输入，再把乘法结果和 level.flat 接到「加法」。使用等级表时，在表中填写对应的 ratio 和 flat 两列。\n" +
                "点「保存节点树并返回试算」，在「试算输出」选最后的加法节点。把攻击填 100、倍率填 0.7、固定加值填 5，「当前试算结果」应为 75。点「把当前节点设为运行时输出」，再点「保存图资产」。已是运行时输出时直接保存。");
            formulaShortcut.clicked += () => scroll.ScrollTo(formulaStart);
            AddStep(content, "6.2 绑定公式，核对整条结算", "流程资产 Inspector → 结算环节（Stages） → 基础伤害 → 计算公式（Formula）",
                "把上一步的公式拖到「计算公式」。在流程资产 Inspector 看「整体结算公式」，从第一步读到实扣生命。例中的 75 是基础伤害，后面还要按顺序计算本招启用的分段倍率、防御、易伤和护盾等环节。\n" +
                "回到技能的「分段命中与公式结算」节点，看这招实际启用的步骤与所选等级的数值。点环节旁的「查看公式」可试算，点「用原生节点树编辑连线」可改运算。修改公共公式会影响引用它的技能。只改这一招时，先点「制作本招专用流程」。");
            AddStep(content, "6.3 生成战斗执行的独立 C# 模块", "结算节点或流程资产 Inspector → 结算规则树 → 生成结算 C#",
                "展开「结算规则树」，从每个环节的输出核对运算和输入。点「生成结算 C#」，工作台会在本游戏内容根目录的 Generated/Damage 中定位生成的 .cs。等 Unity 编译完成，点「打开结算 C#」可查看源码，在 Preview 试放并核对实际耗盾和扣血。生成的脚本会自动登记流程 ID 和构造方法。正式战斗首次使用该流程时按 ID 创建模块，后续命中复用它。\n" +
                "修改公式连线、常量或流程顺序后，点「重新生成结算 C#」。技能等级数值、节点启用的环节和每段倍率会在战斗中读取。");
            AddStep(content, "7. 需要灼烧等状态时，创建 Buff 并接到技能", "Buff 状态 → 从 Buff 模板新建",
                "先打开「选择状态」查找已有 Buff。要新增灼烧，可选「持续伤害」模板，填写唯一的「新状态 UID」和显示名，点「创建状态并引用模板图」。设置持续时间和每跳伤害，点「保存状态库」。新建整个状态库的入口是 Project 窗口右键 → Create → Soft Kitty → Data Objects → Over Time Effect Data，建好后在 Soft Kitty Data Settings 绑定。\n" +
                "要在接触时施加状态，在投射物节点选「添加动作 · 投射物接触受击体时 → 持续效果」。要在本段结算成功后施加，先配置直接结算的伤害流程，再选「添加动作 · 每段伤害结算成功时 → 持续效果」。在新节点的「状态」里选择 Buff。使用 MCC 原生伤害图时，把状态动作接到图内的命中成功分支。");
            AddStep(content, "8. 保存并试放验收", "技能编辑 → 保存；Preview → 快速试放",
                "选择友方、敌方和出招方向。例如让敌方向友方出招，依次检查出手动作、发射挂点、实际受击者、命中次数、生命变化和 Buff 层数。在相同条件下点「再次试放所选技能」，核对结果。\n" +
                "有参考战报时，可在 Project 窗口右键 → Create → Soft Kitty → 单次施法伤害记录，填好记录后拖入「对照战报（可选）」。正式角色初值在「角色属性」修改，「临时基础值」只用于本次试放。");
        }

        private static Label AddStep(VisualElement content, string title, string location, string instructions)
        {
            var heading = new Label(title);
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.fontSize = 15;
            content.Add(heading);
            var path = new Label(location);
            path.style.whiteSpace = WhiteSpace.Normal;
            path.style.marginBottom = 4;
            content.Add(path);
            var body = new Label(instructions);
            body.style.whiteSpace = WhiteSpace.Normal;
            body.style.marginBottom = 16;
            content.Add(body);
            return heading;
        }
    }
}
