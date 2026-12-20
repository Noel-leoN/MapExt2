// RentControlSection — 租金参数调控（内容组件，无 toggle 按钮）

import React from "react";
import { useValue } from "cs2/api";
import { SliderControl } from "../components/SliderControl";
import {
    rentMultRes$, rentMultCom$, rentMultInd$,
    landValueEnv$, serviceBonus$,
    setRentMultRes, setRentMultCom, setRentMultInd,
    setLandValueEnv, setServiceBonus,
    lvFactorRes$, lvFactorCom$, lvFactorInd$,
    levelFactorRes$, levelFactorCom$, levelFactorInd$,
    setLvFactorRes, setLvFactorCom, setLvFactorInd,
    setLevelFactorRes, setLevelFactorCom, setLevelFactorInd,
    appliedEcoFix$, appliedHouseholdProperty$,
    resetRentControl,
} from "../bindings";
import styles from "../mapext.module.scss";
import { useTranslation } from "../locales";

export const RentControlSection: React.FC = () => {
    const t = useTranslation();

    // 9 项租金公式滑块仅在 EconomyFix && HouseholdProperty 生效时启用；
    // 2 项地价因子滑块（Env. Factor / Svc. Bonus）随 LandValueSystemMod 全模式常驻，始终保持可调
    const ecoFix = useValue(appliedEcoFix$);
    const householdProp = useValue(appliedHouseholdProperty$);
    const rentFormulaDisabled = !(ecoFix && householdProp);
    const rentFormulaTip = !ecoFix ? t("disabledByEcoMaster") : t("disabledNeedHouseholdProp");

    return (
        <div className={styles.detailContent}>
            <div className={styles.detailTitle}>{t("rentControlTitle")}</div>

            {/* === 租金总乘数 === */}
            <SliderControl
                label="Res. Rent"
                binding={rentMultRes$}
                commit={setRentMultRes}
                min={0} max={200} step={5}
                tooltip={t("rentRes")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="Com. Rent"
                binding={rentMultCom$}
                commit={setRentMultCom}
                min={0} max={200} step={5}
                tooltip={t("rentCom")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="Ind. Rent"
                binding={rentMultInd$}
                commit={setRentMultInd}
                min={0} max={200} step={5}
                tooltip={t("rentInd")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />

            <div className={styles.sectionDivider} />

            {/* === 地价因子（全模式常亮可调） === */}
            <SliderControl
                label="Env. Factor"
                binding={landValueEnv$}
                commit={setLandValueEnv}
                min={0} max={100} step={5}
                tooltip={t("envFactor")}
            />
            <SliderControl
                label="Svc. Bonus"
                binding={serviceBonus$}
                commit={setServiceBonus}
                min={0} max={200} step={10}
                tooltip={t("svcBonus")}
            />

            <div className={styles.sectionDivider} />

            {/* === 地价贡献系数 === */}
            <SliderControl
                label="LV Res."
                binding={lvFactorRes$}
                commit={setLvFactorRes}
                min={0} max={200} step={5}
                tooltip={t("lvFactorRes")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="LV Com."
                binding={lvFactorCom$}
                commit={setLvFactorCom}
                min={0} max={200} step={5}
                tooltip={t("lvFactorCom")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="LV Ind."
                binding={lvFactorInd$}
                commit={setLvFactorInd}
                min={0} max={200} step={5}
                tooltip={t("lvFactorInd")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />

            <div className={styles.sectionDivider} />

            {/* === 等级贡献系数 === */}
            <SliderControl
                label="Level Res."
                binding={levelFactorRes$}
                commit={setLevelFactorRes}
                min={0} max={200} step={5}
                tooltip={t("levelFactorRes")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="Level Com."
                binding={levelFactorCom$}
                commit={setLevelFactorCom}
                min={0} max={200} step={5}
                tooltip={t("levelFactorCom")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />
            <SliderControl
                label="Level Ind."
                binding={levelFactorInd$}
                commit={setLevelFactorInd}
                min={0} max={200} step={5}
                tooltip={t("levelFactorInd")}
                disabled={rentFormulaDisabled}
                disabledTooltip={rentFormulaTip}
            />

            <button
                className={styles.resetButton}
                onClick={resetRentControl}
            >
                {t("reset")}
            </button>
        </div>
    );
};
