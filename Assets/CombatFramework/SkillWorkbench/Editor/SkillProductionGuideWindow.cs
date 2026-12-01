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

            var damageShortcut = new Button { text = "从零制作伤害流程并生成 C#" };
            content.Add(damageShortcut);

            AddStep(content, "设置本工程的技能目录", "工作台顶部 → 游戏技能路径总配置",
                "空工程先点「Tools → 技能工作台 → 一键搭建技能环境」，自动绑定数据库、标签库、默认选目标规则、伤害流程和试放场景。\n" +
                "需要手动指定内容目录时，点「新建配置」并保存到 Assets/Resources/ 下的本游戏目录。点「查看配置」可选择单位标签库，并可分别设置各目录、战斗数据库和试放场景。点字段右侧的「？」查看填法。要绑定或替换整份配置，把配置资产拖到工作台顶部引用框，也可点框右侧的小圆圈选择。");
            var profile = GameSkillPaths.Current;
            AddStep(content, "逻辑资源 · 决定技能怎样生效",
                profile ? "技能目录　" + FolderPath(profile.skillFolder) + "\n角色目录　" + FolderPath(profile.roleFolder) +
                    "\n公式目录　" + FolderPath(profile.formulaFolder) : "先在工作台顶部绑定游戏技能路径总配置，即可查看逻辑目录。",
                "把技能图、等级表和专用投射物配置存入对应招式目录。选目标规则、Buff 规则、角色属性和伤害公式也属于逻辑资源，执行前必须同步取得。\n" +
                "例如要改飞剑速度或命中范围，在「产生投射物」节点打开投射物配置，调整初速度或命中盒。要改扣血，沿接触事件找到结算节点，核对它引用的等级表和公式。");
            AddStep(content, "表现资源 · 决定玩家看到和听到什么",
                profile ? "美术资源目录　" + FolderPath(profile.artFolder) : "绑定总配置后，可在这里查看美术资源目录。",
                "在美术资源目录按招式归档专用动作、剑身、拖尾、受击特效和音效。多招共用的材质、贴图或模型只存一份，由各招引用。\n" +
                "换飞剑外观时，在投射物配置里直接选择飞行、拖尾和命中特效 Prefab。命中火花生成在战斗场景根节点，在实际接触点播完后销毁。首帧必需的角色动作在进场前备齐，发射、接触和扣血由逻辑节点决定。");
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
                "在结算动作里把「计算方式」设为「技能伤害流程」。已有流程可直接绑定。要从头制作，按下面的例子建一条单段伤害流程。");
            var damageStart = AddStep(content, "6.1 新建主流程，安排结算顺序", "结算节点 → 新建公共流程 → 定位资源 → Inspector → 结算环节（Stages）",
                "点「新建公共流程」，命名并保存。工作台会把它绑到当前节点，并填入模板环节。点「定位资源」编辑这份新资产。如果从已有公共流程改一招，先点「制作本招专用流程」。\n" +
                "本例按「基础伤害 → 暴击 → 护盾吸收 → 扣减生命」执行。在新流程中移除命中判定、分段占比、目标防御和易伤。点列表底部的「+」，把新增项的类型设为 Modify Damage（数值修正），标识填 crit，显示名称填「暴击」，拖到基础伤害之后。\n" +
                "实战数值流程以基础伤害开始，以扣减生命结束。中间可组合现有环节，也可以多次使用「数值修正」。");
            damageShortcut.clicked += () => scroll.ScrollTo(damageStart);
            AddStep(content, "6.2 从空白公式算出基础伤害", "公式与数值 → 新建数值公式 → 用原生节点树编辑连线",
                "把公式命名为「基础攻击」。创建一个属性变量，实体接施法者，属性选攻击（atk）。再建两个动态变量，名称填 level.ratio 和 level.flat。\n" +
                "把攻击和 level.ratio 接到「乘法」，把乘积和 level.flat 接到「加法」。点「保存节点树并返回试算」，在「试算输出」选最后的加法。输入攻击 100、倍率 0.7、加值 5，「当前试算结果」应为 75。\n" +
                "点「把当前节点设为运行时输出」并「保存图资产」。如果加法已是运行时输出，直接保存。回到流程 Inspector，把「基础攻击」拖到「基础伤害 → 计算公式」。");
            AddStep(content, "6.3 给暴击绑定公式，给技能绑定等级表", "公式与数值 → 新建数值公式 → 在流程 Inspector 绑定到暴击",
                "新建「双倍伤害」公式，用动态变量 hit.value 读取上一环节的伤害，接到「乘法」，另一个输入接常量 2。选乘法为运行时输出，保存并绑定到「暴击 → 计算公式」。先将「触发概率」留空，让每次试放都能验证双倍伤害。以后要做 25% 暴击，可给「触发概率」绑定输出 0.25 的公式。\n" +
                "「护盾吸收」读取受击者当前的有效护盾，「扣减生命」把余下伤害写入生命。这两步的「计算公式」留空即可。\n" +
                "回到技能结算节点，未绑定等级表时点「新建本技能等级表」。在 1 级填写攻击倍率（ratio）0.7、固定加值（flat）5，然后保存技能。这两个字段供实战读取。上一步填写的试算输入只在试算页生效。");
            AddStep(content, "6.4 核对规则并生成独立 C#", "结算节点或流程 Inspector → 结算规则树 → 生成结算 C#",
                "读「整体结算公式」核对顺序，展开「结算规则树」检查输入，再到结算节点确认「本次结算参与的环节」。点「生成结算 C#」，等 Unity 编译完成，点「打开结算 C#」查看生成的脚本。文件位于 Assets/GameContent/ 下对应游戏的 Generated/Damage/。\n" +
                "工作台同时生成流程 ID 与构造方法的绑定。正式战斗首次使用时按 ID 直接创建模块，随后复用，策划无需写代码或手动注册。修改公式连线、公式常量或流程结构后，点「重新生成结算 C#」。只调整等级表数值、分段倍率或本招的环节开关，保存配置即可。\n" +
                "删除伤害流程资产时，Unity 会清理这个流程生成的 .cs 及其 .meta。若删除的是被流程引用的数值公式，应先给受影响的环节换上新公式，再重新生成。");
            AddStep(content, "6.5 试放，核对实际扣血", "Preview → 快速试放",
                "使用 1 级技能，施法者攻击设为 100，目标满血 500，先用无护盾目标。启用「暴击」时，一次命中应扣 150，剩余生命 350。回到结算节点，在「本次结算参与的环节」中取消「暴击」，恢复目标满血再试，应扣 75，剩余 425。\n" +
                "验证护盾时，保持「暴击」关闭，让满血目标带 8 点有效护盾再命中。75 点伤害应先耗盾 8，再扣血 67，剩余生命 433。");
            AddStep(content, "7. 需要灼烧等状态时，创建 Buff 并接到技能", "Buff 状态 → 从 Buff 模板新建",
                "先打开「选择状态」查找已有 Buff。要新增灼烧，可选「持续伤害」模板，填写唯一的「新状态 UID」和显示名，点「创建状态并引用模板图」。设置持续时间和每跳伤害，点「保存状态库」。新建整个状态库的入口是 Project 窗口右键 → Create → Soft Kitty → Data Objects → Over Time Effect Data，建好后在 Soft Kitty Data Settings 绑定。\n" +
                "要在接触时施加状态，在投射物节点选「添加动作 · 投射物接触受击体时 → 持续效果」。要在本段结算成功后施加，先配置直接结算的伤害流程，再选「添加动作 · 每段伤害结算成功时 → 持续效果」。在新节点的「状态」里选择 Buff。使用 MCC 原生伤害图时，把状态动作接到图内的命中成功分支。");
            AddStep(content, "8. 保存并试放验收", "技能编辑 → 保存；Preview → 快速试放",
                "选择友方、敌方和出招方向。例如让敌方向友方出招，依次检查出手动作、发射挂点、实际受击者、命中次数、生命变化和 Buff 层数。在相同条件下点「再次试放所选技能」，核对结果。\n" +
                "有参考战报时，可在 Project 窗口右键 → Create → Soft Kitty → 单次施法伤害记录，填好记录后拖入「对照战报（可选）」。正式角色初值在「角色属性」修改，「临时基础值」只用于本次试放。");
        }

        private static string FolderPath(DefaultAsset folder)
        {
            var path = GameSkillPaths.PathOf(folder);
            return AssetDatabase.IsValidFolder(path) ? path : "请在「查看配置」中选择文件夹";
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
