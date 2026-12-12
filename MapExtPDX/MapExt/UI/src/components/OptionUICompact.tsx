import { ModuleRegistry } from "cs2/modding";
import styles from "./OptionUICompact.module.scss";

// === 目标设置页 ID 与原版前端模块路径 ===
// ModSetting.id = Assembly.Name + "." + Namespace + "." + Type.Name（见 ModSetting.cs）
const MAPEXT_PAGE_ID = "MapExt2.MapExtPDX.Mod";

const OPTION_PAGE_PATH = "game-ui/menu/components/options-screen/option-page/option-page.tsx";
const ROW_FIELD_SCSS_PATH = "game-ui/menu/widgets/field/row-field.module.scss";
const LABEL_SCSS_PATH = "game-ui/menu/widgets/label/label.module.scss";
const BUTTON_SCSS_PATH = "game-ui/menu/widgets/button/button.module.scss";

const warned = new Set<string>();
function warnOnce(key: string, message: string): void {
    if (warned.has(key)) return;
    warned.add(key);
    console.warn(`[MapExt2] Option UI: ${message}`);
}

/** 单处注入：抛错或返回 false 时都只记一次 warn（registry 抛的是字符串，一律 String(err)） */
function tryRegister(name: string, action: () => boolean): boolean {
    try {
        if (action()) return true;
        warnOnce(`fail:${name}`, `failed to extend ${name}: target export or class key missing`);
        return false;
    } catch (err) {
        warnOnce(`err:${name}`, `failed to extend ${name}: ${String(err)}`);
        return false;
    }
}

/**
 * 仅对 🅼 MAPEXT 设置页的非搜索态追加祖先作用域类。
 * 原版 registry.extend 对非 .scss 模块不检查导出 s[t] 是否存在，改名时会传入 undefined 且不抛错；
 * 因此通过回调内 ok 标志判定成功与否（同时不限死 typeof === "function"，兼容未来 React.memo 包装）。
 */
function extendOptionPage(registry: ModuleRegistry, scopeClass: string): boolean {
    if (!scopeClass) return false;
    let ok = false;
    registry.extend(OPTION_PAGE_PATH, "OptionPage", ((Component: any) => {
        if (!Component) return Component;
        ok = true;
        return (props: any) => {
            if (props?.page?.id !== MAPEXT_PAGE_ID || props?.isSearch) {
                return <Component {...props} />;
            }
            // 必须合并而非覆盖 props.className：OptionsScreen 传入的 option-section 提供 width/height: 100%
            const existing = typeof props.className === "string" ? props.className : "";
            const tokens = existing.split(/\s+/).filter(Boolean);
            if (!tokens.includes(scopeClass)) tokens.push(scopeClass);
            return <Component {...props} className={tokens.join(" ")} />;
        };
    }) as any);
    return ok;
}

/**
 * 用 3 参数回调改写原版 scss 的 classes[classKey]（两参数写法每次重载 Mod 都会叠类，reset() 撤不掉），
 * 按空白拆分 token 去重。extraClass 无效时在调用 extend 之前即返回 false；回调内始终返回 classes 映射。
 */
function extendClassToken(
    registry: ModuleRegistry,
    scssPath: string,
    classKey: string,
    extraClass: string
): boolean {
    if (!extraClass) return false;
    let ok = false;
    registry.extend(scssPath, "classes", ((classes: any) => {
        const current = classes?.[classKey];
        if (typeof current !== "string" || current.length === 0) return classes;
        const tokens = current.split(/\s+/).filter(Boolean);
        if (!tokens.includes(extraClass)) tokens.push(extraClass);
        ok = true;
        return { ...classes, [classKey]: tokens.join(" ") };
    }) as any);
    return ok;
}

/** 注册 🅼 MAPEXT 设置页紧凑行距；先注册 OptionPage，失败即跳过 SCSS 修改 */
export function registerOptionUICompactUI(registry: ModuleRegistry): void {
    const pageReady = tryRegister("OptionPage", () =>
        extendOptionPage(registry, styles.mapextCompactPage)
    );
    if (!pageReady) return;

    tryRegister("row-field classes.field", () =>
        extendClassToken(registry, ROW_FIELD_SCSS_PATH, "field", styles.mapextOptField)
    );
    tryRegister("label classes.container", () =>
        extendClassToken(registry, LABEL_SCSS_PATH, "container", styles.mapextOptLabel)
    );
    tryRegister("button classes.buttons", () =>
        extendClassToken(registry, BUTTON_SCSS_PATH, "buttons", styles.mapextOptButtons)
    );
}
