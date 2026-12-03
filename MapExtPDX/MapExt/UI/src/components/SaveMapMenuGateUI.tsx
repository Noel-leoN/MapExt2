// SaveMapMenuGateUI — 读档、存盘与开新城界面的模式提示（注入原版菜单组件）
// 判定全部由 C# MapExtMenuUISystem 算好（调用 SaveGateCore，与存档入口闸门同一份规则），这里只按存档、地图 ID 查表渲染。
// 原版模块路径、props 与布局见计划 §1.3（1.7.0f 复核）；每处注入各自隔离，任何一处失败只影响该处。

import {
    Children,
    ComponentType,
    Fragment,
    ReactElement,
    ReactNode,
    cloneElement,
    createContext,
    isValidElement,
    useContext,
} from "react";
import { ModuleRegistry } from "cs2/modding";
import { ValueBinding, useValue } from "cs2/api";
import {
    MenuVerdict,
    MenuVerdictEntry,
    MenuVerdictTable,
    mapVerdicts$,
    menuConfiguredCoreValue$,
    menuCurrentCoreValue$,
    saveVerdicts$,
} from "../bindings";
import { LocaleKey, useTranslation } from "../locales";
import styles from "./SaveMapMenuGateUI.module.scss";

// === 原版模块（1.7.0f） ===
const SAVE_DETAIL_PATH = "game-ui/menu/components/load-game-screen/save-detail/save-detail.tsx";
const MAP_DETAIL_PATH = "game-ui/menu/components/new-game-screen/map-detail/map-detail.tsx";
const DETAIL_SECTION_PATH = "game-ui/menu/components/shared/detail-section/detail-section.tsx";
const SAVE_ITEM_PATH = "game-ui/menu/components/shared/save-item/save-item.tsx";
const SAVE_ITEM_SCSS_PATH = "game-ui/menu/components/shared/save-item/save-item.module.scss";
const SAVE_SLOT_ITEM_PATH = "game-ui/menu/components/shared/save-slot-item/save-slot-item.tsx";
const SAVE_SLOT_ITEM_SCSS_PATH = "game-ui/menu/components/shared/save-slot-item/save-slot-item.module.scss";
const MAP_ITEM_PATH = "game-ui/menu/components/new-game-screen/map-grid/map-item.tsx";

/** 原版地图分块边长（km）：模式值 × 它取整即各模式的通称（14／28／43／57／114 km） */
const TILE_KM = 14.336;

type GateKind = "save" | "map";
type Tone = "green" | "blue" | "yellow" | "red" | "gray";

interface DetailTarget {
    kind: GateKind;
    id: string;
}

// === 判定 → 颜色与横幅文案 ===

/** 颜色只表示点了之后会怎样（计划 G2 表） */
const VERDICT_TONE: Record<MenuVerdict, Tone> = {
    Match: "green",
    Convertible: "blue",
    Stretched: "yellow",
    DegradedConfirm: "yellow",
    Unchecked: "yellow",
    ConvertibleWhenEnabled: "red",
    Mismatch: "red",
    DegradedBlocked: "red",
    Unknown: "gray",
};

const TONE_CLASS: Record<Tone, string> = {
    green: styles.mapextToneGreen,
    blue: styles.mapextToneBlue,
    yellow: styles.mapextToneYellow,
    red: styles.mapextToneRed,
    gray: styles.mapextToneGray,
};

/** 存档只会出现这 7 种判定（不会有 Stretched／Unknown） */
const SAVE_BANNER: Partial<Record<MenuVerdict, LocaleKey>> = {
    Match: "menuSaveMatch",
    Convertible: "menuSaveConvertible",
    ConvertibleWhenEnabled: "menuSaveConvertibleWhenEnabled",
    Mismatch: "menuSaveMismatch",
    Unchecked: "menuSaveUnchecked",
    DegradedConfirm: "menuSaveDegradedConfirm",
    DegradedBlocked: "menuSaveDegradedBlocked",
};

/** 地图只会出现这 8 种判定（不会有 ConvertibleWhenEnabled，"开了转换才能转"是 Stretched 加附加提示） */
const MAP_BANNER: Partial<Record<MenuVerdict, LocaleKey>> = {
    Match: "menuMapMatch",
    Convertible: "menuMapConvertible",
    Stretched: "menuMapStretched",
    Mismatch: "menuMapMismatch",
    Unchecked: "menuMapUnchecked",
    Unknown: "menuMapUnknown",
    DegradedConfirm: "menuMapDegradedConfirm",
    DegradedBlocked: "menuMapDegradedBlocked",
};

// === 小工具 ===

function cx(...names: Array<string | false | null | undefined>): string {
    return names.filter(Boolean).join(" ");
}

/** 模式值 → "57 km"；原版存档（−1）为 14 km，0（标签无法解析、地图面积不可信）为 "? km" */
function sizeLabel(mode: number): string {
    if (mode === -1) return `${Math.floor(TILE_KM)} km`;
    if (mode >= 1) return `${Math.floor(mode * TILE_KM)} km`;
    return "? km";
}

function fill(template: string, values: Record<string, string>): string {
    return template.replace(/\{([A-Z]+)\}/g, (match, key: string) => values[key] ?? match);
}

const warned = new Set<string>();

/** 同一原因只记一次 console.warn（渲染路径上的问题会逐帧重复） */
function warnOnce(key: string, message: string): void {
    if (warned.has(key)) return;
    warned.add(key);
    console.warn(`[MapExt2] ${message}`);
}

/**
 * 查一项的判定。本模式值未就绪（<= 0，即 C# 系统还没注册）或表里没有这一项时返回 null，不渲染任何提示：
 * 防止标签无法解析的存档（模式值 0）在未就绪时被当成相符。
 */
function useVerdict(table$: ValueBinding<MenuVerdictTable>, id: string | null | undefined): MenuVerdictEntry | null {
    const current = useValue(menuCurrentCoreValue$);
    const table = useValue(table$);
    if (current <= 0 || !id) return null;
    return table[id] ?? null;
}

// === 列表徽标 ===

const GateBadge = ({ entry, locked }: { entry: MenuVerdictEntry; locked?: boolean }) => (
    <div className={cx(styles.mapextBadge, TONE_CLASS[VERDICT_TONE[entry[1]] ?? "gray"], locked && styles.mapextBadgeLocked)}>
        {sizeLabel(entry[0])}
    </div>
);

/** SaveItem／SaveSlotItem：外包拉伸容器，徽标放行尾；日期的右侧留位由 classes.date 上的类配合 mapext-has-badge 给出 */
const makeSaveItemExtension = (name: string) => (Original: ComponentType<any>) => {
    const Wrapped = (props: any) => {
        const entry = useVerdict(saveVerdicts$, props?.save?.id);
        return (
            <div className={cx(styles.mapextSaveItemWrap, entry && styles.mapextHasBadge)}>
                <Original {...props} />
                {entry && (
                    <div className={styles.mapextSaveBadgeSlot}>
                        <GateBadge entry={entry} locked={props?.locked} />
                    </div>
                )}
            </div>
        );
    };
    (Wrapped as any).displayName = `MapExt2Gate(${name})`;
    return Wrapped;
};

/** MapItem：外包相对定位容器，角标放右上角 */
const extendMapItem = (Original: ComponentType<any>) => {
    const Wrapped = (props: any) => {
        const entry = useVerdict(mapVerdicts$, props?.map?.id);
        return (
            <div className={styles.mapextMapItemWrap}>
                <Original {...props} />
                {entry && (
                    <div className={styles.mapextMapBadgeSlot}>
                        <GateBadge entry={entry} locked={props?.locked} />
                    </div>
                )}
            </div>
        );
    };
    (Wrapped as any).displayName = "MapExt2Gate(MapItem)";
    return Wrapped;
};

// === 详情区 ===

/** SaveDetail／MapDetail 向其内部的 DetailSection 传选中项；DetailSection 子树里立即清零，嵌套的详情区不受影响 */
const DetailInjectionContext = createContext<DetailTarget | null>(null);

/** SaveDetail／MapDetail：只加 Context，不加 DOM 节点；没有选中项时传 null */
const makeDetailSourceExtension = (kind: GateKind, name: string, getId: (props: any) => string | null | undefined) =>
    (Original: ComponentType<any>) => {
        const Wrapped = (props: any) => {
            const id = getId(props);
            return (
                <DetailInjectionContext.Provider value={id ? { kind, id } : null}>
                    <Original {...props} />
                </DetailInjectionContext.Provider>
            );
        };
        (Wrapped as any).displayName = `MapExt2Gate(${name})`;
        return Wrapped;
    };

/**
 * 摊平 content：递归解包 React.Fragment。Children.toArray 按原位置给子节点定 key（跳过的 false／null 也占位），
 * 插入本 Mod 的节点后原版子节点的 key 不变，不会被重新挂载；嵌套 Fragment 的子节点加上外层 key 作前缀防撞。
 */
function flattenContent(children: ReactNode, prefix: string, out: ReactNode[]): void {
    Children.toArray(children).forEach((child) => {
        if (isValidElement(child) && child.type === Fragment) {
            flattenContent((child.props as any).children, `${prefix}${String(child.key)}/`, out);
        } else if (isValidElement(child) && prefix) {
            out.push(cloneElement(child, { key: `${prefix}${String(child.key)}` }));
        } else {
            out.push(child);
        }
    });
}

/** 运行时取原版 Field（不缓存：其他 Mod 可能在本 Mod 之后改写它，SaveDetail 渲染时用的是当时的值） */
function getVanillaField(registry: ModuleRegistry): ComponentType<any> | null {
    try {
        return registry.get(DETAIL_SECTION_PATH, "Field") ?? null;
    } catch (err) {
        warnOnce("field", `Vanilla Field not found, the map size row falls back to a plain row: ${String(err)}`);
        return null;
    }
}

const makeDetailSectionExtension = (registry: ModuleRegistry) => (Original: ComponentType<any>) => {
    const Wrapped = (props: any) => {
        const target = useContext(DetailInjectionContext);
        const t = useTranslation();
        const current = useValue(menuCurrentCoreValue$);
        const configured = useValue(menuConfiguredCoreValue$);
        const saves = useValue(saveVerdicts$);
        const maps = useValue(mapVerdicts$);

        let content: ReactNode = props?.content;
        const entry = target && current > 0 ? (target.kind === "save" ? saves : maps)[target.id] ?? null : null;
        if (target && entry && content != null) {
            if (isValidElement(content) && content.type === Fragment) {
                content = injectContent(content, target.kind, entry, current, configured, t, getVanillaField(registry));
            } else {
                warnOnce("content", "Unexpected DetailSection content shape, skipped the map size hint");
            }
        }

        // 恒定包一层空 Context：子树里嵌套的详情区不再注入，且不随选中项切换改变元素树形状
        return (
            <DetailInjectionContext.Provider value={null}>
                <Original {...props} content={content} />
            </DetailInjectionContext.Provider>
        );
    };
    (Wrapped as any).displayName = "MapExt2Gate(DetailSection)";
    return Wrapped;
};

function injectContent(
    content: ReactElement,
    kind: GateKind,
    entry: MenuVerdictEntry,
    current: number,
    configured: number,
    t: (key: LocaleKey) => string,
    Field: ComponentType<any> | null,
): ReactNode {
    const [mode, verdict, hint] = entry;
    const size = sizeLabel(mode);
    const values = { SAVE: size, MAP: size, CURRENT: sizeLabel(current), CONFIGURED: sizeLabel(configured) };
    const bannerKey = (kind === "save" ? SAVE_BANNER : MAP_BANNER)[verdict];
    const restartPending = configured > 0 && configured !== current;

    const banner = (
        <div key="mapext-gate-banner" className={cx(styles.mapextBanner, TONE_CLASS[VERDICT_TONE[verdict] ?? "gray"])}>
            {bannerKey && <div>{fill(t(bannerKey), values)}</div>}
            {hint === "EnableConversion" && <div className={styles.mapextBannerNote}>{t("menuHintEnableConversion")}</div>}
            {restartPending && <div className={styles.mapextBannerNote}>{fill(t("menuRestartPending"), values)}</div>}
        </div>
    );

    const value = (
        <>
            <span>{size}</span>
            {kind === "save" && mode === -1 && <span className={styles.mapextFieldNote}>{t("menuVanillaSave")}</span>}
        </>
    );
    const field = Field ? (
        <Field key="mapext-gate-field" label={t("menuSizeLabel")}>
            {value}
        </Field>
    ) : (
        <div key="mapext-gate-field" className={styles.mapextFallbackField}>
            <span>{t("menuSizeLabel")}</span>
            <span>{value}</span>
        </div>
    );

    const children: ReactNode[] = [];
    flattenContent(content.props.children, "", children);

    // 模式行插在第一个原版 Field 之前；找不到就追加到末尾
    const firstField = Field ? children.findIndex((child) => isValidElement(child) && child.type === Field) : -1;
    if (firstField >= 0) children.splice(firstField, 0, field);
    else children.push(field);

    return (
        <Fragment key={content.key ?? undefined}>
            {banner}
            {children}
        </Fragment>
    );
}

// === scss：给原版 classes.date 追加留位类 ===

/**
 * 用 3 参数回调改写 scss 的 classes（两参数写法每次重载 Mod 列表都会叠加一份类名，reset() 撤不掉），按 token 去重。
 * 原版 date 键不存在时不改，返回 false，调用方随之不显示列表徽标，免得徽标压住日期。
 */
function extendDateClass(registry: ModuleRegistry, scssPath: string, extraClass: string): boolean {
    let ok = false;
    registry.extend(scssPath, "classes", ((classes: any) => {
        const date = classes?.date;
        if (typeof date !== "string" || date.length === 0) return classes;
        const tokens = date.split(/\s+/).filter(Boolean);
        if (!tokens.includes(extraClass)) tokens.push(extraClass);
        ok = true;
        return { ...classes, date: tokens.join(" ") };
    }) as any);
    return ok;
}

/** 单处注入：失败只记一次 warn（registry 抛的是字符串，读取失效导出时抛 ReferenceError，一律 String(err)） */
function tryRegister(name: string, action: () => boolean | void): boolean {
    try {
        return action() !== false;
    } catch (err) {
        console.warn(`[MapExt2] Menu gate UI: failed to extend ${name}: ${String(err)}`);
        return false;
    }
}

/** 注册读档、存盘与开新城界面的模式提示；每处注入独立隔离 */
export function registerSaveMapMenuGateUI(registry: ModuleRegistry): void {
    const saveDateReady = tryRegister("save-item classes", () => extendDateClass(registry, SAVE_ITEM_SCSS_PATH, styles.mapextSaveDate));
    const slotDateReady = tryRegister("save-slot-item classes", () => extendDateClass(registry, SAVE_SLOT_ITEM_SCSS_PATH, styles.mapextSaveDate));

    tryRegister("SaveDetail", () => registry.extend(SAVE_DETAIL_PATH, "SaveDetail",
        makeDetailSourceExtension("save", "SaveDetail", (props) => props?.save?.id)));
    tryRegister("MapDetail", () => registry.extend(MAP_DETAIL_PATH, "MapDetail",
        makeDetailSourceExtension("map", "MapDetail", (props) => props?.selectedMap?.id)));
    tryRegister("DetailSection", () => registry.extend(DETAIL_SECTION_PATH, "DetailSection", makeDetailSectionExtension(registry)));

    // 日期留位没加上时不挂列表徽标，免得徽标压住日期
    if (saveDateReady) tryRegister("SaveItem", () => registry.extend(SAVE_ITEM_PATH, "SaveItem", makeSaveItemExtension("SaveItem")));
    else warnOnce("save-item-date", "save-item.module.scss has no date class, save list badges disabled");
    if (slotDateReady) tryRegister("SaveSlotItem", () => registry.extend(SAVE_SLOT_ITEM_PATH, "SaveSlotItem", makeSaveItemExtension("SaveSlotItem")));
    else warnOnce("save-slot-item-date", "save-slot-item.module.scss has no date class, save slot badges disabled");

    tryRegister("MapItem", () => registry.extend(MAP_ITEM_PATH, "MapItem", extendMapItem));
}
