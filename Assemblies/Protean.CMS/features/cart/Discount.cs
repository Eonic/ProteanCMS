using Protean.Providers.DiscountRule;
using System;
using System.Collections;
using System.Data;
using System.Runtime.InteropServices;
using System.Web.Configuration;
using System.Xml;
using static Protean.stdTools;

namespace Protean
{

    public partial class Cms
    {
        public partial class Cart
        {
            public class Discount : IDisposable
            {

                private System.Collections.Specialized.NameValueCollection moCartConfig;
                private System.Collections.Specialized.NameValueCollection moConfig;
                private string mcPriceModOrder;
                private string mcUnitModOrder;
                private string mcModuleName = "Eonic.Discount";

                private bool bIsCartOn = false;
                private bool bIsQuoteOn = false;
                public Cms myWeb;

                private Cart myCart;
                private bool mbRoundUp;
                private bool mbRoundDown;
                private string mcGroups;

                public string mcCurrency;
                public bool bHasPromotionalDiscounts = false;

                private string cPromotionalDiscounts = ",";
                private string cVouchersUsed = ",";

                public enum promoCodeType
                {
                    Open = 0,
                    SingleCode = 1, // was "12N"
                    UseOnce = 2, // was "121"
                    MultiCode = 3 // to be implemented later using tblCode
                }
                //This constructor is added for testing purpose
                public Discount()
                {
                    mcCurrency = "GBP";
                    mbRoundUp = true;
                    mbRoundDown = false;
                    mcPriceModOrder = "Basic_Money,Basic_Percent,Break_Product";
                    mcUnitModOrder = "";
                }

                public Discount(ref Cms aWeb)
                {
                    aWeb.PerfMon.Log("Discount", "New");
                    try
                    {
                        myWeb = aWeb;
                        moConfig = myWeb.moConfig;
                        moCartConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/cart");
                        mcGroups = getGroupsByName();

                        if (myWeb.HasSession)
                        {
                            if (string.IsNullOrEmpty(Convert.ToString(myWeb.moSession["mcCurrency"])))
                            {
                                // NB 19th Feb 2010 - Caused Consultant Portal to fall over here without these
                                // additional checks?
                                if (moCartConfig != null)
                                {
                                    if (moCartConfig["currency"] != null)
                                    {
                                        myWeb.moSession["mcCurrency"] = moCartConfig["currency"];
                                    }
                                }
                            }
                            if (string.IsNullOrEmpty(Convert.ToString(myWeb.moSession["mcCurrency"])))
                                myWeb.moSession["mcCurrency"] = "GBP";

                            mcCurrency = Convert.ToString(myWeb.moSession["mcCurrency"]);
                        }

                        if (moCartConfig != null)
                        {
                            mbRoundUp = string.Equals(Convert.ToString(moCartConfig["Roundup"]), "yes", StringComparison.OrdinalIgnoreCase)
          || string.Equals(Convert.ToString(moCartConfig["Roundup"]), "on", StringComparison.OrdinalIgnoreCase);
                            mbRoundDown = string.Equals(Convert.ToString(moCartConfig["Roundup"]), "down", StringComparison.OrdinalIgnoreCase);
                            mcPriceModOrder = moCartConfig["PriceModOrder"];
                            mcUnitModOrder = moCartConfig["UnitModOrder"];
                        }

                        bIsCartOn = string.Equals(Convert.ToString(moConfig["Cart"]), "on", StringComparison.OrdinalIgnoreCase);
                        bIsQuoteOn = string.Equals(Convert.ToString(moConfig["Quote"]), "on", StringComparison.OrdinalIgnoreCase);

                        mcModuleName = "Eonic.Discount";
                        myWeb.PerfMon.Log("Discount", "New-End");
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "New", ex, "", "", gbDebug);
                    }
                }


                public Discount(ref Cart aCart)
                {
                    try
                    {
                        myWeb = aCart.myWeb;
                        myWeb.PerfMon.Log("Discount", "New");
                        myCart = aCart;
                        moConfig = myWeb.moConfig;
                        moCartConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/cart");

                        mbRoundUp = myCart.mbRoundup;
                        mbRoundDown = myCart.mbRoundDown;

                        if (Convert.ToString(moConfig["Cart"]).ToLower() == "on")
                        {
                            bIsCartOn = true;
                        }

                        if (Convert.ToString(moConfig["Quote"]).ToLower() == "on")
                        {
                            bIsQuoteOn = true;
                        }

                        if (moCartConfig != null)
                        {
                            mcPriceModOrder = moCartConfig["PriceModOrder"];
                            mcUnitModOrder = moCartConfig["UnitModOrder"];
                        }

                        mcModuleName = "Protean.Discount";
                        myWeb.PerfMon.Log("Discount", "New-End");
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "New", ex, "", "", gbDebug);
                    }
                }


                #region Discount Application
                public decimal CheckDiscounts(DataSet oDsCart, XmlElement oCartXML, bool bFullCart, XmlElement oNotesElmt)
                {
                    myWeb.PerfMon.Log("Discount", "CheckDiscounts");
                    if (!bIsCartOn & !bIsQuoteOn)
                        return 0m;
                    DataSet oDsDiscounts = new DataSet();                    
                    var strSQL = new System.Text.StringBuilder();                  
                    var DiscountApplyDate = DateTime.Now;
                    // TS we should add logic here to get the invoiceDate from the xml if it exists. then we can apply historic discounts by refreshing the cartxml.
                   
                   
                    double dDisountAmount = 0d;
                    string validateShippingGroup = string.Empty;                   

                    try
                    {
                        // get cart contentIds
                        var strItemIds = new System.Text.StringBuilder();
                        foreach (XmlElement xmlCartItem in oCartXML.SelectNodes("Item"))
                        {
                            strItemIds.Append(xmlCartItem.GetAttribute("contentId"));
                            strItemIds.Append(",");
                        }
                        string cCartItemIds = strItemIds.ToString();
                        string cPromoCodeUserEntered = getUserEnteredPromoCode(ref oNotesElmt, ref oCartXML); // Check for promotional codes 
                        bool bDefaultPromoCode = false;

                        if (string.IsNullOrEmpty(cPromoCodeUserEntered))
                        {
                            strSQL.Append("select distinct cDiscountName from tblCartDiscountRules inner join tblAudit on nAuditId=nAuditKey and nStatus=1 ");
                            strSQL.Append(" and isnull(dExpireDate,getdate())>=getdate()  where isnull(cDiscountUserCode,'')=''");
                            using (var oDr = myWeb.moDbHelper.getDataReaderDisposable(strSQL.ToString()))
                            {
                                if (oDr != null & oDr.HasRows)
                                {
                                    bDefaultPromoCode = true;
                                }
                            }
                        }
                        if (moCartConfig["CheckCartForDiscountToRequestDiscountCode"] != null)
                        {
                            if (moCartConfig["CheckCartForDiscountToRequestDiscountCode"].ToLower() == "on")
                            {
                                bDefaultPromoCode = true;
                            }
                        }
                        if (!string.IsNullOrEmpty(cCartItemIds) & (bDefaultPromoCode | !string.IsNullOrEmpty(cPromoCodeUserEntered)))
                        {
                            string cUserGroupIds = getUserGroupIDs(); // get the user groups

                            // 'comment----------
                            // ' we selecting all discounts applicable to all Items of the cart.
                            // ' we passing through the cart item ids at any promocode that has been entered
                            // ' we need to include all discount rules applicable to products by virtue of ther group memebership
                            // ' we also needs to include all discount rules that applied to all products after checking they are not in a excluded group
                            // ' we return the cart item id and discount that applied to it.
                            // ' we may have multiple discount per product 
                            // ' In future we may have multiple discount code , right now we can apply one per order.
                            // '
                            if (oCartXML.Attributes["InvoiceDateTime"] != null)
                            {
                                DiscountApplyDate = Convert.ToDateTime(oCartXML.Attributes["InvoiceDateTime"].Value);
                            }

                            cCartItemIds = cCartItemIds.Remove(cCartItemIds.Length - 1);
                            if (myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "bAllProductExcludeGroups"))
                            {
                                // ' call stored procedure else existing code.
                                // ' Passing parameter: cPromoCodeUserEntered,DiscountApplyDate,cUserGroupIds,nCartId
                                // ' This returns all of the discount methods that are relevant for the user, the user group, and
                                //   the product groups and the Date Range for the items in the shopping cart.
                                // ' It does not check specific quanity / amount rules for the current cart these discounts need to be filtered out later.
                                var param = new Hashtable();
                                param.Add("PromoCodeEntered", cPromoCodeUserEntered);
                                param.Add("UserGroupIds", cUserGroupIds);
                                param.Add("CartOrderId", myCart.mnCartId);
                                param.Add("CartOrderDate", DiscountApplyDate);
                                oDsDiscounts = myWeb.moDbHelper.GetDataSet("spCheckDiscounts", "Discount", "Discounts", false, param, CommandType.StoredProcedure);
                            }
                            else
                            {                               
                            }

                            // TS: Add a union in here to add discount rule applied at an order level.
                            // New method introduced to just validate xml nodes values added in cAdditionalXML.
                            // It is used for validation order total, minimum order value and  maximum order value.
                            // If promocode applied to added product in cart, and if user tried to add another product in cart, that time it will validate if total is crossing limit or not.
                            // if total crossed more or less than defined range then it will remove promocode for the user.

                            var oDiscountMessage = oCartXML.OwnerDocument.CreateElement("DiscountMessage");
                            
                            if (oDsDiscounts != null && oDsDiscounts.Tables["Discount"].Rows.Count > 0 && oDsDiscounts.Tables.Contains("Discount"))
                            {
                                //Code to check nUseCount against nUseLimit
                                bool hasUseCountColumn = myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "nUseCount");
                                bool hasUseLimitColumn = myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "nUseLimit");

                                // get order date from cart xml
                                DateTime? orderDate = null; 
                                string cartId = oCartXML.GetAttribute("cartId");
                                if (!string.IsNullOrEmpty(cartId))
                                {
                                    // ✅ Get order insert date from tblAudit (through tblCartOrder)
                                    string sql = @"SELECT a.dInsertDate FROM tblCartOrder cto INNER JOIN tblAudit a ON cto.nAuditId = a.nAuditKey WHERE cto.nCartOrderKey = " + cartId;
                                    orderDate =Convert.ToDateTime(myWeb.moDbHelper.GetDataValue(sql));                                   
                                }
                                for (int i = oDsDiscounts.Tables["Discount"].Rows.Count - 1; i >= 0; i--)
                                {
                                    DataRow dr = oDsDiscounts.Tables["Discount"].Rows[i];
                                    int useCount = 0; int useLimit = 0;                                  

                                    if (hasUseCountColumn && dr["nUseCount"] != DBNull.Value)
                                        useCount = Convert.ToInt32(dr["nUseCount"]);

                                    if (hasUseLimitColumn && dr["nUseLimit"] != DBNull.Value)
                                        useLimit = Convert.ToInt32(dr["nUseLimit"]);

                                    // Remove if discount has reached its limit
                                    if (useLimit > 0 && useCount >= useLimit)
                                    {
                                        bool allowPromoUse = false;
                                        // Allow if promo code applied yeasterday and try to proceed order today.
                                        if (orderDate.HasValue)
                                        {
                                            TimeSpan diff = DateTime.Now - orderDate.Value;
                                            if (diff.TotalMinutes >= 5)
                                            {
                                                allowPromoUse = true;
                                            }
                                        }
                                        if (!allowPromoUse)
                                        {
                                            // Remove this promo from the dataset
                                            oDsDiscounts.Tables["Discount"].Rows.Remove(dr);
                                            oDiscountMessage.InnerXml = "<span class=\"msg-1030\">The promo code you have provided has already been used the maximum number of times.</span>";
                                            oCartXML.AppendChild(oDiscountMessage);
                                        }
                                    }
                                }
                            }

                            // TS: Move to new CheckDiscounts                            
                            if (oDsDiscounts != null)
                            {
                                if (oDsDiscounts.Tables["Discount"].Rows.Count > 0)
                                {
                                    XmlDocument oXmlDiscounts = new XmlDocument();
                                    oXmlDiscounts.LoadXml(oDsDiscounts.GetXml());
                                    oDiscountMessage = CheckDiscounts(oXmlDiscounts.DocumentElement, ref oCartXML, ref cPromoCodeUserEntered, myCart);
                                    // check if DiscountMessage has any child nodes (means error message exists)
                                    if (oDiscountMessage != null && oDiscountMessage.SelectSingleNode("span") != null)
                                    {
                                        return 0m; // exit early because discount is invalid
                                    }
                                    Protean.Providers.DiscountRule.ReturnProvider oDiscRuleProv = new Protean.Providers.DiscountRule.ReturnProvider();
                                    IdiscountRuleProvider oDisProvider = oDiscRuleProv.Get();
                                    // put all db funtions in it                                  
                                    decimal nTotalSaved = oDisProvider.FinalCartUpdateDB(ref oCartXML, ref myWeb, mbRoundUp, ref myCart); 

                                    if (!bFullCart)
                                        oCartXML.InnerXml = "";
                                    return nTotalSaved;
                                }
                                else
                                {
                                    foreach (XmlElement oItemElmt in oCartXML.SelectNodes("Item"))
                                    {
                                        // later sites are dependant on these values
                                        oItemElmt.SetAttribute("originalPrice", Round(oItemElmt.GetAttribute("price"), bForceRoundup: mbRoundUp).ToString());
                                        oItemElmt.SetAttribute("unitSaving", 0.ToString());
                                        oItemElmt.SetAttribute("itemSaving", 0.ToString());
                                        oItemElmt.SetAttribute("discount", 0m.ToString("0.00"));
                                        oItemElmt.SetAttribute("itemTotal", (Convert.ToDouble(oItemElmt.GetAttribute("price")) * Convert.ToDouble(oItemElmt.GetAttribute("quantity"))).ToString());
                                    }
                                    oDsDiscounts = null;
                                }
                            }
                            else
                            {
                                if (!string.IsNullOrEmpty(cPromoCodeUserEntered))
                                {                                    
                                    oDiscountMessage.InnerXml = "<span class=\"msg-1030\">The code you have provided is invalid for this transaction</span>";
                                    oCartXML.AppendChild(oDiscountMessage);
                                    // If promociode appiled and then it is inactive then also remove from cart also
                                    RemoveDiscountCode();
                                }
                                return 0m;
                            }
                           
                        }
                        // TS: END Move to new CheckDiscounts, below code is else part for if CartItemIds is empty or PromoCodeUserEntered is empty

                        // 'code to validate exchange functionality
                        else if (string.IsNullOrEmpty(cCartItemIds) & !string.IsNullOrEmpty(cPromoCodeUserEntered))
                        {
                            strSQL.Append(" SELECT tblCartDiscountRules.cDiscountCode, tblCartDiscountRules.bDiscountIsPercent, ");
                            strSQL.Append("tblCartDiscountRules.nDiscountCompoundBehaviour, tblCartDiscountRules.nDiscountValue from tblCartDiscountRules where cDiscountCode='" + cPromoCodeUserEntered + "'");
                            // oDsDiscounts = myWeb.moDbHelper.GetDataSet(strSQL.ToString, "Discount", "Discounts")
                            // dDisountAmount = oDsDiscounts.Tables("Discount").Rows(0)("nDiscountValue")
                            using (var oDr = myWeb.moDbHelper.getDataReaderDisposable(strSQL.ToString()))
                            {
                                if (oDr.HasRows)
                                {
                                    while (oDr.Read())
                                        dDisountAmount = Convert.ToDouble(oDr["nDiscountValue"]);
                                }
                            }
                            return (decimal)dDisountAmount;
                        }
                        else
                        {
                            foreach (XmlElement oItemElmt in oCartXML.SelectNodes("Item"))
                            {
                                // later sites are dependant on these values
                                oItemElmt.SetAttribute("originalPrice", Round(oItemElmt.GetAttribute("price"), bForceRoundup: mbRoundUp).ToString());
                                oItemElmt.SetAttribute("unitSaving", 0.ToString());
                                oItemElmt.SetAttribute("itemSaving", 0.ToString());
                                oItemElmt.SetAttribute("discount", 0m.ToString("0.00"));
                                oItemElmt.SetAttribute("itemTotal", (Convert.ToDouble(oItemElmt.GetAttribute("price")) * Convert.ToDouble(oItemElmt.GetAttribute("quantity"))).ToString());

                            }
                            return 0m;
                        }                        
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "CheckDiscounts", ex, "", "", gbDebug);
                    }
                    finally
                    {
                    }
                    return default;
                } 

                public XmlElement CheckDiscounts(XmlElement oXmlDiscounts, ref XmlElement oCartXML, ref string AppliedCode, Cart myCart)
                {
                    try {
                        bool isApplicable = false;
                        int ProviderType = 0;
                        int nPromocodeApplyFlag = 0;
                        //ProviderType = Convert.ToInt32(discountNode.SelectSingleNode("nDiscountCodeType")?.InnerText ?? "0");
                        Protean.Providers.DiscountRule.ReturnProvider oDiscRuleProv = new Protean.Providers.DiscountRule.ReturnProvider();
                        IdiscountRuleProvider oDisProvider = oDiscRuleProv.Get();

                        // Loop through the oDiscountXml to get the provider Type and run checkApplicable
                        // Create a fresh XML doc for final output
                        XmlDocument oFinalDiscounts = new XmlDocument();
                        XmlElement root = oFinalDiscounts.CreateElement("Discounts");
                        oFinalDiscounts.AppendChild(root);
                        XmlNodeList discountNodes = oXmlDiscounts.SelectNodes("//Discount");
                        var discountNodeList = new System.Collections.Generic.List<XmlNode>();
                        foreach (XmlNode discountNodeItem in discountNodes)
                        {
                            discountNodeList.Add(discountNodeItem);
                        }
                        foreach (XmlNode discountNode in discountNodeList)
                        {
                            // Single code rules only apply when the matching code has been entered.
                            // They are still returned without a code so the discount code box is shown (bHasPromotionalDiscounts).
                            int.TryParse(discountNode.SelectSingleNode("nDiscountCodeType")?.InnerText, out int nRuleCodeType);
                            if (nRuleCodeType == (int)promoCodeType.SingleCode)
                            {
                                string cRuleUserCode = (discountNode.SelectSingleNode("cDiscountUserCode")?.InnerText ?? "").Trim();
                                if (cRuleUserCode != "")
                                {
                                    bHasPromotionalDiscounts = true;
                                }
                                if (!string.Equals(cRuleUserCode, (AppliedCode ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                                {
                                    discountNode.ParentNode.RemoveChild(discountNode);
                                    continue;
                                }
                            }
                            if (oDisProvider != null)
                            {
                                isApplicable = oDisProvider.CheckDiscountApplicable(discountNode, ref oCartXML, out ProviderType);
                                if (isApplicable)
                                {                                    
                                    // Append discount to oCartXML
                                    oDisProvider.UpdateCartXMLwithDiscounts(discountNode, oCartXML, ref oFinalDiscounts);                                   
                                }
                                else
                                {
                                    discountNode.ParentNode.RemoveChild(discountNode); // remove invalid discounts
                                }
                            }                            
                        }

                        // Check if FinalDiscounts XML has no discount nodes
                        if (oFinalDiscounts == null || oFinalDiscounts.SelectNodes("/Discounts/Item").Count == 0)
                        {                          
                            var oDiscountMessage = oCartXML.OwnerDocument.CreateElement("DiscountMessage");
                            // oDiscountMessage.InnerXml = "<span class=\"msg-1030\">The code you have provided is invalid for this transaction</span>";
                            oDiscountMessage.InnerXml = "";
                            oCartXML.AppendChild(oDiscountMessage);

                            // remove invalid code from cart
                            RemoveDiscountCode();
                            foreach (XmlElement oItemElmt in oCartXML.SelectNodes("Item"))
                            {
                                // later sites are dependant on these values
                                oItemElmt.SetAttribute("originalPrice", Round(oItemElmt.GetAttribute("price"), bForceRoundup: mbRoundUp).ToString());
                                oItemElmt.SetAttribute("unitSaving", 0.ToString());
                                oItemElmt.SetAttribute("itemSaving", 0.ToString());
                                oItemElmt.SetAttribute("discount", 0m.ToString("0.00"));
                                oItemElmt.SetAttribute("itemTotal", (Convert.ToDouble(oItemElmt.GetAttribute("price")) * Convert.ToDouble(oItemElmt.GetAttribute("quantity"))).ToString());
                            }
                            return oDiscountMessage;  // return cart early, no discount applied
                        }
                        else
                        {
                            // If we have a valid discount code, we can apply it to the cart
                            // Based on providerType 1,2,3... get the actual provider
                            IdiscountRuleProvider ApplicableProviderType = oDiscRuleProv.Get(ProviderType);
                            if (ApplicableProviderType != null)
                            {
                                // now need to make sure there are no discounts that have been applied more than once.
                                // revisit for optimization - nita
                                foreach (XmlElement oItemElmt in oFinalDiscounts.SelectNodes("/Discounts/Item"))
                                {

                                    int[] nDiscConts = new int[] { 0 };
                                    string cDiscConts = ",";
                                    foreach (XmlElement oDupElmt in oItemElmt.SelectNodes("Discount"))
                                    {
                                        if (cDiscConts.Contains("," + oDupElmt.GetAttribute("nDiscountKey") + ","))
                                        {
                                            oItemElmt.RemoveChild(oDupElmt);
                                        }
                                        else
                                        {
                                            cDiscConts += oDupElmt.GetAttribute("nDiscountKey") + ",";
                                        }
                                    }
                                }

                                // Itterate through those that have a cDiscountUserCode and store them to global variables
                                // so we can deactivate the codes on completed order.
                                foreach (XmlElement oItemElmt in oFinalDiscounts.SelectNodes("/Discounts/Item/Discount[@cDiscountUserCode!='' or @nDiscountCodeType='3']"))
                                {

                                    bHasPromotionalDiscounts = true;
                                    string cDiscountUserCode = oItemElmt.GetAttribute("cDiscountUserCode").ToLower();
                                    promoCodeType nDiscountCodeType = (promoCodeType)Convert.ToInt16(oItemElmt.GetAttribute("nDiscountCodeType").ToLower());

                                    if (nDiscountCodeType == promoCodeType.MultiCode)
                                    {
                                        // if the code is empty then we remove the rule, otherwise we will process it.
                                        if (string.IsNullOrEmpty(AppliedCode))
                                        {
                                            oItemElmt.ParentNode.RemoveChild(oItemElmt);
                                        }
                                        else
                                        {
                                            // do nothing we will process this rule because it matches the incoming query which contains the code.
                                        }
                                    }
                                    //else if (!((cDiscountUserCode ?? "") == (AppliedCode.ToLower() ?? "")))
                                    //{
                                    //    oItemElmt.ParentNode.RemoveChild(oItemElmt);
                                    //}
                                    else if (nDiscountCodeType == promoCodeType.UseOnce)
                                    {
                                        if (!cPromotionalDiscounts.Contains("," + oItemElmt.GetAttribute("nDiscountKey") + ","))
                                        {
                                            cPromotionalDiscounts += oItemElmt.GetAttribute("nDiscountKey") + ",";
                                        }
                                    }
                                }

                                foreach (XmlElement oItemElmt in oFinalDiscounts.SelectNodes("/Discounts/Item/Discount[@CodeUsedId!='']"))
                                {
                                    cVouchersUsed += oItemElmt.GetAttribute("CodeUsedId") + ",";
                                }

                                // Look through the oDiscountXml to apply each discount rule by providerType
                                // Price Modifiers
                                string[] cPriceModifiers = new string[] { "Basic_Money", "Basic_Percent", "Break_Product" };

                                if (!string.IsNullOrEmpty(mcPriceModOrder))
                                    cPriceModifiers = mcPriceModOrder.Split(',');
                                int nPriceCount = 0;
                                ApplicableProviderType.ApplyDiscount(ref oFinalDiscounts, ref nPriceCount, mbRoundUp, ref myCart, cPriceModifiers, ref nPromocodeApplyFlag, ref oCartXML);

                                // move this to CheckDiscounts 
                                oDisProvider.FinalUpdateCartXMLwithDiscounts(ref oCartXML, oFinalDiscounts, mbRoundUp);

                                // update the cart xml- added condition for test cases only
                                if (oCartXML.SelectSingleNode("/Order/@shippingCost")?.Value != "" && oCartXML.SelectSingleNode("/Order/@shippingCost")?.Value != null)
                                {
                                    if (bHasPromotionalDiscounts)
                                    {
                                        oCartXML.SetAttribute("showDiscountCodeBox", "true");
                                    }
                                    //for multiple items in cart, that time need sum of all item total to update order total in cart xml after discount applied.
                                    double Total = 0;
                                    var itemNodes = oCartXML.SelectNodes("/Order/Item");
                                    foreach (XmlNode item in itemNodes)
                                    {
                                        double itemTotal = 0;
                                        double.TryParse(item.Attributes["itemTotal"]?.Value, out itemTotal);
                                        Total += itemTotal;
                                    }
                                    myCart.updateTotals(ref oCartXML, Total, Convert.ToDouble(oCartXML.SelectSingleNode("/Order/@shippingCost")?.Value), oCartXML.SelectSingleNode("/Order/@shippingType")?.Value);
                                }
                            }
                        }                      
                        
                        //updated CartXML with Discounts Applied.
                        return oCartXML;
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "CheckDiscounts", ex, "", "", gbDebug);
                    }
                    finally
                    {

                    }

                    return default;
                }

                public virtual void RecordDiscountUsage(ref XmlElement oCartElmt)
                {
                    string sDiscoutCode = oCartElmt.FirstChild.SelectSingleNode("Notes/PromotionalCode").InnerText;
                    int discountKey = 0;
                    XmlNode discountNode = oCartElmt.SelectSingleNode("//Discount");
                    if (discountNode != null && discountNode.Attributes["nDiscountKey"] != null)
                    {
                        discountKey = Convert.ToInt32(discountNode.Attributes["nDiscountKey"].Value);
                    }
                    if (myWeb.moDbHelper.checkTableColumnExists("tblSingleUsePromoCode", "PromoCode"))
                    {
                        if (myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "nUseLimit"))
                        {
                            DataSet oDS = new DataSet();
                            if (myWeb.moDbHelper.checkDBObjectExists("spRecordDiscountUsage", Tools.Database.objectTypes.StoredProcedure))
                            {
                                var param = new Hashtable();
                                param.Add("OrderId", myCart.mnCartId);
                                param.Add("PromoCode", sDiscoutCode);
                                param.Add("DiscountId", discountKey);
                                oDS = myWeb.moDbHelper.GetDataSet("spRecordDiscountUsage", "Discount", "Discount", false, param, CommandType.StoredProcedure);
                            }
                        }
                        else
                        {
                            string sSql = "Insert into tblSingleUsePromoCode (OrderId, PromoCode) values (";
                            sSql += myCart.mnCartId + ",'";
                            sSql += sDiscoutCode + "')";
                            myWeb.moDbHelper.ExeProcessSql(sSql);
                        }
                    }
                }

                private string getUserEnteredPromoCode(ref XmlElement xmlNotes, ref XmlElement xmlCart)
                {

                    string cPromotionalCode = "";

                    // try to get it from promocodeFromExternalRef in cart xml
                    cPromotionalCode = xmlCart.GetAttribute("promocodeFromExternalRef");

                    // try to get it from request
                    if (string.IsNullOrEmpty(cPromotionalCode))
                    {
                        cPromotionalCode = myWeb.moRequest["promocode"];
                    }

                    // try to get it from cart xml
                    if (string.IsNullOrEmpty(cPromotionalCode))
                    {
                        XmlElement oPromoElmt = (XmlElement)xmlNotes.SelectSingleNode("//Notes/PromotionalCode");
                        if (oPromoElmt != null)
                            cPromotionalCode = oPromoElmt.InnerText;
                    }

                    // try to get it from cart xform
                    if (string.IsNullOrEmpty(cPromotionalCode))
                    {
                        // Dim oXform As xForm = New xForm
                        // oXform.moPageXML = myWeb.moPageXml
                        cPromotionalCode = myWeb.moRequest["//Notes/PromotionalCode"];
                        // If Not oXform.Instance.SelectSingleNode("descendant-or-self::PromotionalCode") Is Nothing Then
                        // cPromotionalCode = oXform.Instance.SelectSingleNode("descendant-or-self::PromotionalCode").InnerText
                        // End If
                    }


                    return "" + cPromotionalCode;


                }

                private string getUserGroupIDs()
                {
                    try
                    {

                        long nNonAuthenticatedUsersGroupId;
                    long nAuthenticatedUsersGroupId;
                    long nAllsersGroupId = 0;
                    var strGroupIds = new System.Text.StringBuilder();
                    nNonAuthenticatedUsersGroupId = Convert.ToInt64("0" + myWeb.moConfig["NonAuthenticatedUsersGroupId"]);
                    nAuthenticatedUsersGroupId = Convert.ToInt64("0" + myWeb.moConfig["AuthenticatedUsersGroupId"]);

                    // start by adding the all user group, 0
                    strGroupIds.Append(nAllsersGroupId.ToString());


                    if (myWeb.mnUserId > 0)
                    {
                        // user  logged in
                        XmlNodeList xNodeList;
                        strGroupIds.Append(",");
                        // add Authenticated User Group 
                        strGroupIds.Append(nAuthenticatedUsersGroupId.ToString());

                        XmlElement xUserXml = (XmlElement)myWeb.moPageXml.SelectSingleNode("Page/User");
                        if (xUserXml is null)
                        {
                            xUserXml = myWeb.GetUserXML((long)myWeb.mnUserId);
                        }
                        // get user's groups
                        xNodeList = xUserXml.SelectNodes("Group");
                        foreach (XmlElement xmlRole in xNodeList)
                        {
                            strGroupIds.Append(",");
                            strGroupIds.Append(xmlRole.GetAttribute("id"));
                        }
                    }

                    else
                    {
                        // user not logged in
                        strGroupIds.Append(",");
                        strGroupIds.Append(nNonAuthenticatedUsersGroupId.ToString());
                    }

                    return strGroupIds.ToString();
                    }
                    // Thats all folks!
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_ApplyToCart", ex, "", "", gbDebug);
                        return null;
                    }
                }

                public decimal Discount_ApplyToCart(ref XmlElement oCartXML, XmlDocument oDiscountXml)
                {
                    myWeb.PerfMon.Log("Discount", "Discount_ApplyToCart");
                    try
                    {
                        // for basic we need to loop through and apply the new price
                        // also link the discounts applied
                        // for price
                        // for units
                        XmlElement oPriceElmt;
                        // the item
                        var nDelIDs = new int[1];
                        decimal nTotalSaved = 0m;

                        // Item ID
                        var nLineTotalSaving = default(decimal);
                        foreach (XmlElement oItemElmt in oCartXML.SelectNodes("Item"))
                        {
                            int nId = Convert.ToInt16(oItemElmt.GetAttribute("id"));
                            oPriceElmt = (XmlElement)oDiscountXml.SelectSingleNode("Discounts/Item[@id=" + nId + "]/DiscountPrice");
                            if (oPriceElmt != null)
                            {

                                // NB 16/02/2010 added rounding
                                decimal nNewUnitPrice = Round(oPriceElmt.GetAttribute("UnitPrice"), bForceRoundup: mbRoundUp);
                                decimal nNewTotal = Convert.ToDecimal(oPriceElmt.GetAttribute("Total"));
                                decimal nUnitSaving = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitSaving"));
                                nLineTotalSaving = Convert.ToDecimal(oPriceElmt.GetAttribute("TotalSaving"));


                                // set up new attreibutes and change price
                                oItemElmt.SetAttribute("id", nId.ToString());
                                // NB 16/02/2010 added rounding
                                oItemElmt.SetAttribute("originalPrice", Round(oItemElmt.GetAttribute("price"), bForceRoundup: mbRoundUp).ToString());
                                oItemElmt.SetAttribute("price", nNewUnitPrice.ToString());
                                oItemElmt.SetAttribute("unitSaving", nUnitSaving.ToString());
                                oItemElmt.SetAttribute("itemSaving", nLineTotalSaving.ToString());
                                oItemElmt.SetAttribute("itemTotal", nNewTotal.ToString());

                                // this will change
                                nTotalSaved += nLineTotalSaving;



                                // now to add the discount items to the cart
                                foreach (XmlElement oDiscountElmt in oDiscountXml.SelectNodes("Discounts/Item[@id=" + nId + "]/Discount[((@nDiscountCat=1 or @nDiscountCat=2) and @Applied=1) or (@nDiscountCat=3) or (@nDiscountCat=5)]"))
                                {
                                    oDiscountElmt.SetAttribute("AppliedToCart", 1.ToString());
                                    oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oDiscountElmt.CloneNode(true), true));
                                }
                                XmlElement oTmpElmt = (XmlElement)oDiscountXml.SelectSingleNode("Discounts/Item[@id=" + nId + "]/DiscountPrice");
                                oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oTmpElmt.CloneNode(true), true));
                            }

                            // That was the Price Modifiers done, now for the unit modifiers (not group yet)
                            // TS: I don't really understand this next bit, if anyone does can you document it better.

                            foreach (XmlElement oDiscountItemTest in oDiscountXml.SelectNodes("Discounts/Item[@id=" + nId + "]/DiscountItem"))
                            {
                                if (Convert.ToDecimal(oDiscountItemTest.GetAttribute("TotalSaving")) <= Convert.ToDecimal(oItemElmt.GetAttribute("itemTotal")))
                                {
                                    oDiscountItemTest.SetAttribute("AppliedToCart", 1.ToString());
                                    oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oDiscountItemTest.CloneNode(true), true));
                                    XmlElement oDiscountInfo = (XmlElement)oDiscountXml.SelectSingleNode("Discounts/Item[@id=" + nId + "]/Discount[@nDiscountKey=" + oDiscountItemTest.GetAttribute("nDiscountKey") + "]");
                                    if (oDiscountInfo != null)
                                    {
                                        oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oDiscountInfo.CloneNode(true), true));
                                    }
                                    oItemElmt.SetAttribute("itemTotal", (Convert.ToDouble(oItemElmt.GetAttribute("itemTotal")) - Convert.ToDouble(oDiscountItemTest.GetAttribute("TotalSaving"))).ToString());
                                    nLineTotalSaving += Convert.ToDecimal(oDiscountItemTest.GetAttribute("TotalSaving"));
                                    nTotalSaved += Convert.ToDecimal(oDiscountItemTest.GetAttribute("TotalSaving"));
                                }
                                else if (Tools.Number.IsNumeric(oDiscountItemTest.GetAttribute("nDiscountCat")))
                                {
                                    if (Convert.ToDouble(oDiscountItemTest.GetAttribute("nDiscountCat")) == 4d)
                                    {
                                        if (nDelIDs[0] == 0)
                                        {
                                            nDelIDs[0] = Convert.ToInt16(oDiscountItemTest.GetAttribute("nDiscountKey"));
                                        }
                                        else
                                        {
                                            Array.Resize(ref nDelIDs, nDelIDs.Length + 1);
                                            nDelIDs[nDelIDs.Length - 1] = Convert.ToInt16(oDiscountItemTest.GetAttribute("nDiscountKey"));
                                        }
                                    }

                                    else
                                    {

                                        // Discount greater than quanity on this line.... should give discount overall

                                        oDiscountItemTest.SetAttribute("AppliedToCart", 1.ToString());
                                        oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oDiscountItemTest.CloneNode(true), true));
                                        XmlElement oDiscountInfo = (XmlElement)oDiscountXml.SelectSingleNode("Discounts/Item[@id=" + nId + "]/Discount[@nDiscountKey=" + oDiscountItemTest.GetAttribute("nDiscountKey") + "]");
                                        if (oDiscountInfo != null)
                                        {
                                            oItemElmt.AppendChild(oItemElmt.OwnerDocument.ImportNode(oDiscountInfo.CloneNode(true), true));
                                        }
                                        oItemElmt.SetAttribute("itemTotal", (Convert.ToDouble(oItemElmt.GetAttribute("itemTotal")) - Convert.ToDouble(oDiscountItemTest.GetAttribute("TotalSaving"))).ToString());
                                        nLineTotalSaving += Convert.ToDecimal(oDiscountItemTest.GetAttribute("TotalSaving"));
                                        nTotalSaved += Convert.ToDecimal(oDiscountItemTest.GetAttribute("TotalSaving"));
                                    }


                                }
                            }

                            // also need to save the total discount in the cart
                            // TS added in April 09
                            string cUpdtSQL = "UPDATE tblCartItem SET nDiscountValue = " + nLineTotalSaving + " WHERE nCartItemKey = " + nId;
                            myWeb.moDbHelper.ExeProcessSql(cUpdtSQL);

                        }
                        // End If


                        if (!(nDelIDs[0] == 0))
                        {
                            int nIX;
                            var loopTo = nDelIDs.Length - 1;
                            for (nIX = 0; nIX <= loopTo; nIX++)
                            {
                                foreach (XmlElement nDelElmt in oCartXML.SelectNodes(
                                    "descendant-or-self::DiscountItem[@nDiscountKey=" + nDelIDs[nIX] + "] | " +
                                    "descendant-or-self::Discount[@nDiscountKey=" + nDelIDs[nIX] + "]"))
                                {
                                    nDelElmt.ParentNode.RemoveChild(nDelElmt);
                                }
                            }
                        }


                        return nTotalSaved;
                    }
                    // Thats all folks!
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_ApplyToCart", ex, "", "", gbDebug);
                    }

                    return default;
                }
                #endregion

                #region Discount Rule Application

                private void Discount_Basic_Money(ref XmlDocument oDiscountXML, ref int nPriceCount, ref string cFreeShippingMethods, [Optional, DefaultParameterValue("")] ref string strbFreeGiftBox)
                {
                    // this will work basic monetary discounts
                    myWeb.PerfMon.Log("Discount", "Discount_Basic_Money");
                    XmlElement oDiscountLoop;
                    XmlElement oPriceElmt;
                    bool bApplyOnTotal = false;
                    double RemainingAmountToDiscount = 0d;
                    try
                    {
                        // loop through the items
                        var AmountToDiscount = default(decimal);
                        foreach (XmlElement oItemLoop in oDiscountXML.SelectNodes("Discounts/Item"))
                        {
                            // check for promotional codes

                            // look for new price element, if not one, create one
                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("Item/DiscountPrice");
                            if (oPriceElmt is null)
                            {
                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nPrice;
                                nPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                // set default attributes
                                oPriceElmt = oDiscountXML.CreateElement("DiscountPrice");
                                oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("OriginalUnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("UnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                oItemLoop.AppendChild(oPriceElmt);
                            }
                            // loop through the basic money discounts'
                            foreach (XmlElement currentODiscountLoop in oItemLoop.SelectNodes("Discount[@bDiscountIsPercent=0 and @nDiscountCat=1 and not(@Applied='1')]"))
                            {
                                oDiscountLoop = currentODiscountLoop;
                                // now work out new unit prices etc

                                decimal nNewPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                AmountToDiscount = Convert.ToDecimal(oDiscountLoop.GetAttribute("nDiscountValue"));
                                if (!string.IsNullOrEmpty(oDiscountLoop.GetAttribute("nDiscountRemaining")))
                                {
                                    AmountToDiscount = Convert.ToDecimal(oDiscountLoop.GetAttribute("nDiscountRemaining"));
                                }


                                nNewPrice = (decimal)((double)nNewPrice - (double)AmountToDiscount / Convert.ToDouble(oItemLoop.GetAttribute("quantity")));

                                if (nNewPrice > 0m & bApplyOnTotal == false) // only apply it if its not gonna go below 0
                                {

                                    var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");

                                    // this works the price out for this discount based on previous stuff
                                    nPriceCount += 1;
                                    oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                    oPriceLine.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey"));
                                    oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceLine.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - (double)nNewPrice).ToString());
                                    oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    oPriceElmt.AppendChild(oPriceLine);

                                    // this works the overall price
                                    oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());

                                    // we will always apply these
                                    oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    foreach (XmlElement oDiscountElmt in oDiscountXML.SelectNodes("Discounts/Item/Discount[@nDiscountKey=" + oDiscountLoop.GetAttribute("nDiscountKey") + "]"))
                                    {

                                        // set shipping option after applied promocode
                                        // If (cFreeShippingMethods <> "") Then
                                        // myCart.updateGCgetValidShippingOptionsDS(cFreeShippingMethods)
                                        // End If
                                        if (oDiscountLoop.SelectSingleNode("bApplyToOrder") != null)
                                        {
                                            if (oDiscountLoop.SelectSingleNode("bApplyToOrder").InnerText.ToString() == "True")
                                            {
                                                oDiscountElmt.SetAttribute("Applied", 1.ToString());
                                                if (AmountToDiscount == 0m)
                                                {
                                                    bApplyOnTotal = true;
                                                }
                                                else
                                                {
                                                    bApplyOnTotal = false;
                                                }
                                            }
                                        }
                                    }
                                }

                                // if apply on total is true in discount rule, set flag to true
                                // which will skip flag status to true.
                                else
                                {

                                    nNewPrice = 0m;

                                    var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");
                                    nPriceCount += 1;
                                    oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                    oPriceLine.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey"));
                                    oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceLine.SetAttribute("UnitSaving", oPriceElmt.GetAttribute("UnitPrice"));
                                    oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    oPriceElmt.AppendChild(oPriceLine);

                                    // this works the overall price
                                    oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());
                                    oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    // we will always apply these
                                    oDiscountLoop.SetAttribute("Applied", 1.ToString());
                                    RemainingAmountToDiscount = RemainingAmountToDiscount + Convert.ToDouble(oPriceLine.GetAttribute("TotalSaving"));
                                    // set the discount remianing if this rule is available on other products..
                                    foreach (XmlElement oDiscountElmt in oDiscountXML.SelectNodes("Discounts/Item/Discount[@nDiscountKey=" + oDiscountLoop.GetAttribute("nDiscountKey") + "]"))
                                    {
                                        // 'oDiscountElmt.SetAttribute("nDiscountRemaining", oDiscountLoop.GetAttribute("nDiscountValue") - oPriceLine.GetAttribute("TotalSaving"))

                                        if (oDiscountLoop.SelectSingleNode("bApplyToOrder") != null)
                                        {
                                            if (oDiscountLoop.SelectSingleNode("bApplyToOrder").InnerText.ToString() == "True")
                                            {
                                                if (AmountToDiscount == 0m)
                                                {
                                                    bApplyOnTotal = true;
                                                }
                                                else
                                                {
                                                    bApplyOnTotal = false;
                                                    oDiscountElmt.SetAttribute("nDiscountRemaining", (Convert.ToDouble(oDiscountLoop.GetAttribute("nDiscountValue")) - RemainingAmountToDiscount).ToString());
                                                }
                                            }
                                        }
                                        else
                                        {
                                            oDiscountElmt.SetAttribute("nDiscountRemaining", (Convert.ToDouble(oDiscountLoop.GetAttribute("nDiscountValue")) - Convert.ToDouble(oPriceLine.GetAttribute("TotalSaving"))).ToString());
                                        }
                                    }
                                }
                            }


                            // Code for setting default delivery option if discount code option is 'Giftbox'

                            if (!string.IsNullOrEmpty(strbFreeGiftBox) & oItemLoop.SelectSingleNode("Discount") != null)
                            {
                                myCart.updatePackagingForFreeGiftDiscount(oItemLoop.Attributes["id"].Value, AmountToDiscount);

                                if (moConfig["GiftBoxDiscount"] != null & moConfig["GiftBoxDiscount"] == "on")
                                {
                                    string sSql;
                                    var strSQL = new System.Text.StringBuilder();
                                    DataSet oDs;
                                    sSql = "select nShippingMethodId from tblCartOrder where nCartOrderKey=" + myCart.mnCartId;
                                    oDs = myWeb.moDbHelper.getDataSetForUpdate(sSql, "Order", "Cart");
                                    if (moConfig["eShippingMethodId"] != null & moConfig["DefaultShippingMethodId"] != null)
                                    {
                                        if (Equals(oDs.Tables[0].Rows[0]["nShippingMethodId"], moConfig["eShippingMethodId"]))
                                        {
                                            myCart.updateGCgetValidShippingOptionsDS(moConfig["DefaultShippingMethodId"]);
                                        }
                                    }
                                }

                            }

                            // Code added for if value basic is Free Shipping then set discount amount=0 and if multiple delivery free shipping selected then 
                            // chose lowest one price
                            foreach (XmlElement currentODiscountLoop1 in oItemLoop.SelectNodes("Discount[@bDiscountIsPercent=2 and @nDiscountCat=1 and not(@Applied='1')]"))
                            {
                                oDiscountLoop = currentODiscountLoop1;
                                Discount_Basic_FreeShipping(ref oDiscountXML, ref nPriceCount, ref cFreeShippingMethods, ref strbFreeGiftBox);
                            }

                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_Basic_Money", ex, "", "", gbDebug);
                    }
                }

                private void Discount_Basic_FreeShipping(ref XmlDocument oDiscountXML, ref int nPriceCount, ref string cFreeShippingMethods, [Optional, DefaultParameterValue("")] ref string strbFreeGiftBox)
                {
                    // this will work basic monetary discounts
                    myWeb.PerfMon.Log("Discount", "Discount_Basic_Money");
                    XmlElement oPriceElmt;
                    bool bApplyOnTotal = false;
                    double RemainingAmountToDiscount = 0d;
                    try
                    {
                        // loop through the items
                        foreach (XmlElement oItemLoop in oDiscountXML.SelectNodes("Discounts/Item"))
                        {
                            // check for promotional codes

                            // look for new price element, if not one, create one
                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("Item/DiscountPrice");
                            if (oPriceElmt is null)
                            {
                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nPrice;
                                nPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                // set default attributes
                                oPriceElmt = oDiscountXML.CreateElement("DiscountPrice");
                                oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("OriginalUnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("UnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                oItemLoop.AppendChild(oPriceElmt);
                            }

                            decimal AmountToDiscount;
                            // loop through the basic money discounts'
                            foreach (XmlElement oDiscountLoop in oItemLoop.SelectNodes("Discount[@bDiscountIsPercent=2 and @nDiscountCat=1 and not(@Applied='1')]"))
                            {
                                // now work out new unit prices etc

                                decimal nNewPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                AmountToDiscount = Convert.ToDecimal(oDiscountLoop.GetAttribute("nDiscountValue"));
                                if (!string.IsNullOrEmpty(oDiscountLoop.GetAttribute("nDiscountRemaining")))
                                {
                                    AmountToDiscount = Convert.ToDecimal(oDiscountLoop.GetAttribute("nDiscountRemaining"));
                                }


                                nNewPrice = (decimal)((double)nNewPrice - (double)AmountToDiscount / Convert.ToDouble(oItemLoop.GetAttribute("quantity")));

                                if (nNewPrice > 0m & bApplyOnTotal == false) // only apply it if its not gonna go below 0
                                {

                                    var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");

                                    // this works the price out for this discount based on previous stuff
                                    nPriceCount += 1;
                                    oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                    oPriceLine.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey"));
                                    oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceLine.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - (double)nNewPrice).ToString());
                                    oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    oPriceElmt.AppendChild(oPriceLine);

                                    // this works the overall price
                                    oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());

                                    // we will always apply these
                                    oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    foreach (XmlElement oDiscountElmt in oDiscountXML.SelectNodes("Discounts/Item/Discount[@nDiscountKey=" + oDiscountLoop.GetAttribute("nDiscountKey") + "]"))
                                    {

                                        // set shipping option after applied promocode
                                        if (!string.IsNullOrEmpty(cFreeShippingMethods))
                                        {
                                            myCart.updateGCgetValidShippingOptionsDS(cFreeShippingMethods);
                                        }
                                        if (oDiscountLoop.SelectSingleNode("bApplyToOrder") != null)
                                        {
                                            if (oDiscountLoop.SelectSingleNode("bApplyToOrder").InnerText.ToString() == "True")
                                            {
                                                oDiscountElmt.SetAttribute("Applied", 1.ToString());
                                                if (AmountToDiscount == 0m)
                                                {
                                                    bApplyOnTotal = true;
                                                }
                                                else
                                                {
                                                    bApplyOnTotal = false;
                                                }
                                            }
                                        }
                                    }
                                }

                                // if apply on total is true in discount rule, set flag to true
                                // which will skip flag status to true.
                                else
                                {

                                    nNewPrice = 0m;

                                    var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");
                                    nPriceCount += 1;
                                    oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                    oPriceLine.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey"));
                                    oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceLine.SetAttribute("UnitSaving", oPriceElmt.GetAttribute("UnitPrice"));
                                    oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    oPriceElmt.AppendChild(oPriceLine);

                                    // this works the overall price
                                    oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                    oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());
                                    oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                    // we will always apply these
                                    oDiscountLoop.SetAttribute("Applied", 1.ToString());
                                    RemainingAmountToDiscount = RemainingAmountToDiscount + Convert.ToDouble(oPriceLine.GetAttribute("TotalSaving"));
                                    // set the discount remianing if this rule is available on other products..
                                    foreach (XmlElement oDiscountElmt in oDiscountXML.SelectNodes("Discounts/Item/Discount[@nDiscountKey=" + oDiscountLoop.GetAttribute("nDiscountKey") + "]"))
                                    {
                                        // 'oDiscountElmt.SetAttribute("nDiscountRemaining", oDiscountLoop.GetAttribute("nDiscountValue") - oPriceLine.GetAttribute("TotalSaving"))

                                        if (oDiscountLoop.SelectSingleNode("bApplyToOrder") != null)
                                        {
                                            if (oDiscountLoop.SelectSingleNode("bApplyToOrder").InnerText.ToString() == "True")
                                            {
                                                if (AmountToDiscount == 0m)
                                                {
                                                    bApplyOnTotal = true;
                                                }
                                                else
                                                {
                                                    bApplyOnTotal = false;
                                                    oDiscountElmt.SetAttribute("nDiscountRemaining", (Convert.ToDouble(oDiscountLoop.GetAttribute("nDiscountValue")) - RemainingAmountToDiscount).ToString());
                                                }
                                            }
                                        }
                                        else
                                        {
                                            oDiscountElmt.SetAttribute("nDiscountRemaining", (Convert.ToDouble(oDiscountLoop.GetAttribute("nDiscountValue")) - Convert.ToDouble(oPriceLine.GetAttribute("TotalSaving"))).ToString());
                                        }
                                    }
                                }
                            }

                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_Basic_Money", ex, "", "", gbDebug);
                    }
                }
                private void Discount_Break_Product(ref XmlDocument oDiscountXML, ref int nPriceCount)
                {
                    // this will work basic monetary discounts
                    myWeb.PerfMon.Log("Discount", "Discount_Break_Product");
                    XmlElement oPriceElmt;
                    try
                    {
                        // loop through the items
                        foreach (XmlElement oItemLoop in oDiscountXML.SelectNodes("Discounts/Item"))
                        {
                            // look for new price element, if not one, create one
                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("DiscountPrice");
                            if (oPriceElmt is null)
                            {
                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nPrice;
                                nPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                // set default attributes
                                oPriceElmt = oDiscountXML.CreateElement("DiscountPrice");
                                oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("OriginalUnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("UnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                oItemLoop.AppendChild(oPriceElmt);

                                // Need to loop through all the breaks and get highest break
                            }
                            XmlElement oPriceBreakElmt = null;
                            XmlElement oQuantityBreakElmt = null;
                            foreach (XmlElement oTmpLoop in oItemLoop.SelectNodes("Discount[@nDiscountCat=2]"))
                            {
                                // here we go through and find the biggest discount
                                if (oPriceBreakElmt != null)
                                {
                                    if (string.Compare(oTmpLoop.GetAttribute("nDiscountMinPrice"), oPriceElmt.GetAttribute("Total"), StringComparison.OrdinalIgnoreCase) <= 0 &&
     string.Compare(oTmpLoop.GetAttribute("nDiscountMinPrice"), oPriceBreakElmt.GetAttribute("nDiscountMinPrice"), StringComparison.OrdinalIgnoreCase) > 0)
                                    {
                                        oPriceBreakElmt = oTmpLoop;
                                    }
                                }
                                else if (Tools.Number.IsNumeric(oTmpLoop.GetAttribute("nDiscountMinPrice")) & Tools.Number.IsNumeric(oPriceElmt.GetAttribute("Total")))
                                {
                                    if (Convert.ToDecimal(oTmpLoop.GetAttribute("nDiscountMinPrice")) <= Convert.ToDecimal(oPriceElmt.GetAttribute("Total")))
                                    {
                                        oPriceBreakElmt = oTmpLoop;
                                    }
                                }

                                if (oQuantityBreakElmt != null)
                                {
                                    if (string.Compare(oTmpLoop.GetAttribute("nDiscountMinQuantity"), oPriceElmt.GetAttribute("Units"), StringComparison.OrdinalIgnoreCase) <= 0 &&
    string.Compare(oTmpLoop.GetAttribute("nDiscountMinQuantity"), oQuantityBreakElmt.GetAttribute("nDiscountMinQuantity"), StringComparison.OrdinalIgnoreCase) > 0)
                                    {
                                        oQuantityBreakElmt = oTmpLoop;
                                    }
                                }
                                else if (Tools.Number.IsNumeric(oTmpLoop.GetAttribute("nDiscountMinQuantity")) &&
          string.Compare(oTmpLoop.GetAttribute("nDiscountMinQuantity"),
                         oPriceElmt.GetAttribute("Units"),
                         StringComparison.OrdinalIgnoreCase) <= 0)
                                {
                                    oQuantityBreakElmt = oTmpLoop;
                                }

                            }

                            // which is going to be the bigger discount
                            XmlElement oTestElmt = null;
                            XmlElement oHighestElmt = null;
                            decimal nCurrentSaving = 0m;

                            long nUnits = Convert.ToInt64(oPriceElmt.GetAttribute("Units"));
                            decimal nUnitPrice = 0m;
                            decimal nTotal = 0m;
                            decimal nUnitSaving = 0m;
                            decimal nTotalSaving = 0m;


                            int nTestStatus = 0; // 0=Price, 1=Quantity
                        ResumeTest:
                            ;

                            if (nTestStatus == 2)
                                goto FinishTest;
                            if (nTestStatus == 1)
                                oTestElmt = oQuantityBreakElmt;
                            if (nTestStatus == 0)
                                oTestElmt = oPriceBreakElmt;
                            if (oTestElmt is null)
                                goto NextTestLoop;
                            // now the actual test
                            if (oTestElmt != null)
                            {
                                nUnitPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                // work out depending on value/percent
                                if (Convert.ToDouble(oTestElmt.GetAttribute("bDiscountIsPercent")) == 0d)
                                {
                                    nUnitPrice = (decimal)(nUnitPrice - Convert.ToDecimal(oTestElmt.GetAttribute("nDiscountValue")));
                                }
                                else
                                {
                                    nUnitPrice = Round((double)nUnitPrice * ((100d - Convert.ToDouble(oTestElmt.GetAttribute("nDiscountValue"))) / 100d), bForceRoundup: mbRoundUp);
                                }
                                // make the totals
                                nTotal = nUnitPrice * nUnits;
                                nUnitSaving = (decimal)(Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - (double)nUnitPrice);
                                nTotalSaving = (decimal)((double)nUnitSaving * Convert.ToDouble(oPriceElmt.GetAttribute("Units")));
                                // if its higher than current we make that the item to use
                                if (nTotalSaving > nCurrentSaving)
                                {
                                    nCurrentSaving = nTotalSaving;
                                    oHighestElmt = oTestElmt;
                                }
                            }

                        NextTestLoop:
                            ;

                            nTestStatus += 1;
                            goto ResumeTest;
                        FinishTest:
                            ;

                            if (oHighestElmt is null)
                                goto NoDiscount;
                            // Dim nNewPrice As Decimal = oPriceElmt.GetAttribute("UnitPrice")
                            // nNewPrice = nNewPrice - oHighestElmt.GetAttribute("nDiscountValue")
                            // If nNewPrice > 0 Then 'only apply it if its not gonna go below 0
                            var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");
                            // this works the overall price
                            oPriceElmt.SetAttribute("UnitPrice", nUnitPrice.ToString());
                            oPriceElmt.SetAttribute("Total", (nUnitPrice * nUnits).ToString());
                            oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nUnitPrice).ToString());
                            oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                            // this works the price out for this discount based on previous stuff
                            nPriceCount += 1;
                            oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                            oPriceLine.SetAttribute("nDiscountKey", oHighestElmt.GetAttribute("nDiscountKey"));
                            oPriceLine.SetAttribute("UnitPrice", nUnitPrice.ToString());
                            oPriceLine.SetAttribute("Total", (nUnitPrice * nUnits).ToString());
                            oPriceLine.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nUnitPrice).ToString());
                            oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                            oPriceElmt.AppendChild(oPriceLine);
                            // we will always apply these
                            oHighestElmt.SetAttribute("Applied", 1.ToString());
                        // End If
                        NoDiscount:
                            ;

                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_Basic_Money", ex, "", "", gbDebug);
                    }
                }

                private void Discount_Basic_Percent(ref XmlDocument oDiscountXML, ref int nPriceCount, ref string cFreeShippingMethods)
                {
                    // this will work basic discount discounts
                    myWeb.PerfMon.Log("Discount", "Discount_Basic_Percent");
                    XmlElement oPriceElmt;
                    int nPromocodeApplyFlag = 0;
                    try
                    {
                        foreach (XmlElement oItemLoop in oDiscountXML.SelectNodes("Discounts/Item"))
                        {

                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("DiscountPrice");
                            if (oPriceElmt is null)
                            {
                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nPrice;
                                nPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                oPriceElmt = oDiscountXML.CreateElement("Item/DiscountPrice");
                                oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("OriginalUnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("UnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                oItemLoop.AppendChild(oPriceElmt);
                            }
                            foreach (XmlElement oDiscountLoop in oItemLoop.SelectNodes("Discount[@bDiscountIsPercent=1 and @nDiscountCat=1]"))
                            {

                                decimal nNewPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                nNewPrice = Round((double)nNewPrice * ((100d - Convert.ToDouble(oDiscountLoop.GetAttribute("nDiscountValue"))) / 100d), bForceRoundup: mbRoundUp);

                                var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");

                                nPriceCount += 1;
                                oPriceLine.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey"));
                                oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                oPriceLine.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - (double)nNewPrice).ToString());
                                oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                oPriceElmt.AppendChild(oPriceLine);

                                // this works the overall price

                                oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());
                                oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());

                                oDiscountLoop.SetAttribute("Applied", 1.ToString());
                                nPromocodeApplyFlag = 1;
                            }
                        }
                        // set shipping option after applying promocode
                        if (!string.IsNullOrEmpty(cFreeShippingMethods) & nPromocodeApplyFlag == 1)
                        {
                            myCart.updateGCgetValidShippingOptionsDS(cFreeShippingMethods);
                        }
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_Basic_Percent", ex, "", "", gbDebug);
                    }
                }

                private void Discount_XForPriceY(ref XmlDocument oDiscountXML, ref int nPriceCount)
                {
                    // this will work basic discount discounts
                    myWeb.PerfMon.Log("Discount", "Discount_XForPriceY");
                    XmlElement oPriceElmt;
                    try
                    {
                        foreach (XmlElement oItemLoop in oDiscountXML.SelectNodes("Discounts/Item"))
                        {
                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("DiscountPrice");
                            if (oPriceElmt is null)
                            {
                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nPrice;
                                nPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                oPriceElmt = oDiscountXML.CreateElement("Item/DiscountPrice");
                                oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("OriginalUnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                // oPriceElmt.SetAttribute("UnitPrice", oItemLoop.GetAttribute("price"))
                                oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                oItemLoop.AppendChild(oPriceElmt);
                            }

                            foreach (XmlElement oDiscountLoop in oItemLoop.SelectNodes("Discount[@nDiscountCat=3]"))
                            {
                                int nQX; // Quantity buying
                                int nQY; // For the price of
                                int nTotalQOff; // total number of units we need to deduct
                                int nQ; // Total Quanity

                                nQX = Convert.ToInt16(oDiscountLoop.GetAttribute("nDiscountMinQuantity"));
                                nQY = Convert.ToInt16(oDiscountLoop.GetAttribute("nDiscountValue"));
                                nQ = Convert.ToInt16(oItemLoop.GetAttribute("quantity"));
                                int nQtotal = nQ;
                                string ItemId = oItemLoop.GetAttribute("contentId");

                                // calculate quanties of other items with same ID in the cart, BUT ONLY THE LAST ONE... SO WE APPLY THE DISCOUNT ON THE LAST ITEM
                                // If oItemLoop.SelectNodes("./preceding-sibling::Item[@contentId='" & ItemId & "']").Count > 0 And oItemLoop.SelectNodes("./following-sibling::Item[@contentId='" & ItemId & "']").Count = 0 Then
                                if (oItemLoop.SelectNodes("./preceding-sibling::Item[@contentId='" + ItemId + "' and Discount[@nDiscountCat=3 and not(@Applied='1')]]").Count > 0)
                                {
                                    foreach (XmlElement preceedingItems in oItemLoop.SelectNodes("./preceding-sibling::Item[@contentId='" + ItemId + "' and Discount[@nDiscountCat=3 and not(@Applied='1')]]"))
                                        nQtotal = (int)Math.Round(nQtotal + Convert.ToDouble(preceedingItems.GetAttribute("quantity")));
                                }

                                nTotalQOff = (int)Math.Round(Math.Floor(nQtotal / (double)nQX) * (nQX - nQY));
                                if (nTotalQOff > 0)
                                {
                                    var oDiscount = oDiscountXML.CreateElement("DiscountItem");
                                    oDiscount.SetAttribute("nDiscountKey", oDiscountLoop.GetAttribute("nDiscountKey")); // ID
                                    oDiscount.SetAttribute("nDiscountCat", 3.ToString());
                                    oDiscount.SetAttribute("oldUnits", oPriceElmt.GetAttribute("Units")); // Original Charged Units
                                    oDiscount.SetAttribute("Units", (nQ - nTotalQOff).ToString()); // Now charged Units
                                    oDiscount.SetAttribute("oldTotal", oPriceElmt.GetAttribute("Total")); // original total
                                    oDiscount.SetAttribute("Total", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) * (nQ - nTotalQOff)).ToString()); // Now total
                                    oDiscount.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("Total")) - Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) * (nQ - nTotalQOff)).ToString()); // total saving

                                    oItemLoop.AppendChild(oDiscount);
                                    // set previous items as applied...
                                    foreach (XmlElement preceedingItems in oItemLoop.SelectNodes("./preceding-sibling::Item[@contentId='" + ItemId + "' and Discount[@nDiscountCat=3 and not(@Applied='1')]]"))
                                    {
                                        foreach (XmlElement oDiscountloop2 in preceedingItems.SelectNodes("Discount[@nDiscountCat=3]"))
                                            oDiscountloop2.SetAttribute("Applied", 1.ToString());
                                    }
                                    oDiscountLoop.SetAttribute("Applied", 1.ToString());
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_xForPriceY", ex, "", "", gbDebug);
                    }
                }

                private void Discount_CheapestDiscount(ref XmlDocument oDiscXml, ref int nPriceCount)
                {

                    myWeb.PerfMon.Log("Discount", "Discount_CheapestFree");
                    // this is going to be the wierdest one
                    // we will need to loop through discounts first, then the items
                    XmlElement oItemLoop = null;
                    XmlElement oPriceElmt = null;
                    XmlElement oDiscount = null;
                    XmlElement oCurDiscount = null;
                    try
                    {
                        // need to record all the discount Ids
                        string cIDs = ",";
                        foreach (XmlElement oDiscountLoop in oDiscXml.SelectNodes("descendant-or-self::Discount[@nDiscountCat='4']"))
                        {
                            // For Each oDiscountLoop In oDiscountXML.SelectNodes("descendant-or-self::Discount[@type=4]")
                            if (!cIDs.Contains("," + oDiscountLoop.GetAttribute("nDiscountKey") + ","))
                            {
                                cIDs += oDiscountLoop.GetAttribute("nDiscountKey") + ",";
                            }
                        }
                        // now we have all the keys we can go though them and get the information we need
                        if (cIDs == ",")
                            return;
                        cIDs = cIDs.Substring(1, cIDs.Length - 2);
                        string[] oIDs = cIDs.Split(',');

                        int nMinItems = 1;
                        decimal nDiscountMaxPrice = 0m;
                        decimal nDiscountMinPrice = 0m;


                        int nI;

                        // Step through each individual discount rule
                        for (nI = 0; nI < oIDs.Length; nI++)
                        {
                            //decimal nCheapestPrice = 0m; // records the cheapest price
                            //XmlElement oCheapestItem = null; // records the cheapest item
                            var oAllItems = new XmlElement[1]; // gets all the items so we dont have to do the same loop
                            decimal nValueOfItems = 0m; // records the total value of the items to check
                            int nItemQty = 0;
                            int nQualifyingItemsQty = 0;
                            decimal nDiscountValue;
                            bool bDiscountIsPercent;


                            int i = 0;

                            oCurDiscount = (XmlElement)oDiscXml.SelectSingleNode("Discounts/Item/Discount[@nDiscountKey=" + oIDs[nI] + "]");
                            nDiscountValue = Convert.ToDecimal(oCurDiscount.GetAttribute("nDiscountValue"));
                            bDiscountIsPercent = Convert.ToBoolean(oCurDiscount.GetAttribute("bDiscountIsPercent"));
                            // Set nMinItems
                            if (Tools.Number.IsNumeric(oCurDiscount.GetAttribute("nDiscountMinQuantity")))
                                nMinItems = Convert.ToInt16(oCurDiscount.GetAttribute("nDiscountMinQuantity"));
                            // Set nDiscountMinPrice
                            if (Tools.Number.IsNumeric(oCurDiscount.GetAttribute("nDiscountMinPrice")))
                                nDiscountMinPrice = Convert.ToDecimal(oCurDiscount.GetAttribute("nDiscountMinPrice"));
                            // Set nDiscountMaxPrice
                            if (Tools.Number.IsNumeric(oCurDiscount.SelectSingleNode("nDiscountMaxPrice").InnerText))
                                nDiscountMaxPrice = Convert.ToDecimal(oCurDiscount.SelectSingleNode("nDiscountMaxPrice").InnerText);

                            var aPriceArray = new double[oDiscXml.SelectNodes("Discounts/Item[Discount/@nDiscountKey=" + oIDs[nI] + "]").Count];
                            // Step through each product in the cart associated with current rule
                            foreach (XmlElement currentOItemLoop in oDiscXml.SelectNodes("Discounts/Item[Discount/@nDiscountKey=" + oIDs[nI] + "]"))
                            {
                                oItemLoop = currentOItemLoop;
                                // bool bAllowedDiscount = false;
                                // Dim nCurrentUnitPrice As Decimal = oItemLoop.GetAttribute("price")

                                // NB 16/02/2010
                                // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                decimal nCurrentUnitPrice;
                                nCurrentUnitPrice = Round(oItemLoop.GetAttribute("price"), bForceRoundup: mbRoundUp);


                                oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("DiscountPrice");
                                if (oPriceElmt is null)
                                {
                                    oPriceElmt = oDiscXml.CreateElement("Item/DiscountPrice");
                                    oPriceElmt.SetAttribute("discountId", oIDs[nI]);
                                    oPriceElmt.SetAttribute("OriginalUnitPrice", nCurrentUnitPrice.ToString());
                                    oPriceElmt.SetAttribute("UnitPrice", nCurrentUnitPrice.ToString());
                                    oPriceElmt.SetAttribute("Units", oItemLoop.GetAttribute("quantity"));
                                    oPriceElmt.SetAttribute("Total", ((double)nCurrentUnitPrice * Convert.ToDouble(oItemLoop.GetAttribute("quantity"))).ToString());
                                    // oPriceElmt.SetAttribute("Total", oItemLoop.GetAttribute("price") * oItemLoop.GetAttribute("quantity"))
                                    oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                    oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                    oItemLoop.AppendChild(oPriceElmt);
                                }
                                else
                                {
                                    nCurrentUnitPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                }

                                // calculate the total value of items associated with this discount
                                nValueOfItems = (decimal)(nValueOfItems + (decimal)nCurrentUnitPrice * Convert.ToDecimal(oPriceElmt.GetAttribute("Units")));
                                nItemQty = (int)Math.Round(nItemQty + Convert.ToDouble(oPriceElmt.GetAttribute("Units")));

                                if (nCurrentUnitPrice > nDiscountMinPrice)
                                {
                                    nQualifyingItemsQty = (int)Math.Round(nQualifyingItemsQty + Convert.ToDouble(oPriceElmt.GetAttribute("Units")));
                                }
                                // create an array of prices to discount that we can sort
                                aPriceArray[i] = (double)nCurrentUnitPrice;
                                i = i + 1;
                                // add each item into an array for sorting by price.
                            }

                            // check that anything is below value
                            if (aPriceArray != null)
                            {
                                // sort the prices to discount
                                Array.Sort(aPriceArray);
                                int itemsToDiscount = (int)Math.Round(Math.Floor(nQualifyingItemsQty / (double)nMinItems));

                                decimal nLastPrice = 0m;

                                for (i = 0; i < aPriceArray.Length; i++)
                                {
                                    // step through prices cheapest first
                                    if (aPriceArray[i] > (double)nLastPrice & aPriceArray[i] <= (double)nDiscountMaxPrice & itemsToDiscount > 0)
                                    {
                                        foreach (XmlElement currentOItemLoop1 in oDiscXml.SelectNodes("Discounts/Item[DiscountPrice/@UnitPrice=" + aPriceArray[i] + "]"))
                                        {
                                            oItemLoop = currentOItemLoop1;

                                            nLastPrice = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                            oPriceElmt = (XmlElement)oItemLoop.SelectSingleNode("DiscountPrice");


                                            long nDiscountNumber;
                                            if (Convert.ToDouble(oPriceElmt.GetAttribute("Units")) > itemsToDiscount)
                                            {
                                                nDiscountNumber = itemsToDiscount;
                                            }
                                            else
                                            {
                                                nDiscountNumber = Convert.ToInt64(oPriceElmt.GetAttribute("Units"));
                                            }

                                            oDiscount = oDiscXml.CreateElement("DiscountItem");
                                            itemsToDiscount = (int)(itemsToDiscount - nDiscountNumber);

                                            // define the by Unit Discounted Price
                                            decimal nUnitPriceOriginal = Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice"));
                                            decimal nUnitPriceDiscounted;
                                            if (bDiscountIsPercent)
                                            {
                                                nUnitPriceDiscounted = nUnitPriceOriginal * ((100m - nDiscountValue) / 100m);
                                            }
                                            else if (nUnitPriceOriginal >= nDiscountValue)
                                            {
                                                nUnitPriceDiscounted = nUnitPriceOriginal - nDiscountValue;
                                            }
                                            else
                                            {
                                                nUnitPriceDiscounted = 0m;
                                            }



                                            // nUnitPriceDiscounted = Math.Round(nUnitPriceDiscounted, 2)
                                            nUnitPriceDiscounted = Round(nUnitPriceDiscounted, bForceRoundup: mbRoundUp);

                                            int nUnitCount = Convert.ToInt16(oPriceElmt.GetAttribute("Units"));

                                            if (nDiscountNumber > 0L)
                                            {

                                                decimal nTotalSaving = (nUnitPriceOriginal - nUnitPriceDiscounted) * nDiscountNumber;
                                                oDiscount.SetAttribute("nDiscountKey", oIDs[nI]); // ID
                                                oDiscount.SetAttribute("nDiscountCat", 4.ToString());
                                                oDiscount.SetAttribute("oldUnits", nUnitCount.ToString()); // Original Charged Units
                                                if (nDiscountValue == 100m)
                                                {
                                                    oDiscount.SetAttribute("Units", (nUnitCount - nDiscountNumber).ToString()); // Now charged Units
                                                }
                                                else
                                                {
                                                    oDiscount.SetAttribute("Units", nUnitCount.ToString());
                                                } // Now charged Units

                                                oDiscount.SetAttribute("oldTotal", oPriceElmt.GetAttribute("Total")); // original total
                                                oDiscount.SetAttribute("Total", (Convert.ToDouble(oPriceElmt.GetAttribute("Total")) - (double)nTotalSaving).ToString()); // Now total
                                                oDiscount.SetAttribute("TotalSaving", nTotalSaving.ToString()); // total saving
                                            }

                                            else
                                            {
                                                oDiscount.SetAttribute("nDiscountKey", oIDs[nI]); // ID
                                                oDiscount.SetAttribute("nDiscountCat", 4.ToString());
                                                oDiscount.SetAttribute("oldUnits", nUnitCount.ToString()); // Original Charged Units
                                                oDiscount.SetAttribute("Units", nUnitCount.ToString()); // Now charged Units
                                                oDiscount.SetAttribute("oldTotal", oPriceElmt.GetAttribute("Total")); // original total
                                                oDiscount.SetAttribute("Total", (nUnitPriceOriginal * nUnitCount).ToString()); // Now total
                                                oDiscount.SetAttribute("TotalSaving", 0.ToString());
                                            } // total saving
                                            oItemLoop.AppendChild(oDiscount);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_CheapestFree", ex, "", "", gbDebug);
                    }

                }

                private void Discount_Break_Group(ref XmlDocument oDiscountXML, ref int nPriceCount)
                {
                    myWeb.PerfMon.Log("Discount", "Discount_Break_Group");
                    try
                    {
                        XmlElement oDiscount;
                        var nTotalItems = default(int);
                        var nTotalItemsValue = default(decimal);
                        XmlElement oPriceElmt;
                        XmlElement oItem;

                        string cIDs = ",";
                        foreach (XmlElement currentODiscount in oDiscountXML.SelectNodes("descendant-or-self::Discount[@nDiscountCat=5]"))
                        {
                            oDiscount = currentODiscount;
                            if (!cIDs.Contains("," + oDiscount.GetAttribute("nDiscountKey") + ","))
                            {
                                cIDs += oDiscount.GetAttribute("nDiscountKey") + ",";
                            }
                        }
                        if (cIDs == ",")
                            return;
                        cIDs = cIDs.Substring(1); // Remove first character
                        cIDs = cIDs.Substring(0, cIDs.Length - 1); // Remove last character
                        string[] oIds = cIDs.Split(','); // Split by comma
                        int i = 0;
                        for (i = 0; i < oIds.Length; i++)
                        {
                            foreach (XmlElement currentODiscount1 in oDiscountXML.SelectNodes("descendant-or-self::Discount[@nDiscountKey=" + oIds[i] + "]"))
                            {
                                oDiscount = currentODiscount1;
                                foreach (XmlElement currentOItem in oDiscountXML.DocumentElement.SelectNodes("Item[Discount/@nDiscountKey=" + oDiscount.GetAttribute("nDiscountKey") + "]"))
                                {
                                    oItem = currentOItem;
                                    oPriceElmt = (XmlElement)oItem.SelectSingleNode("DiscountPrice");
                                    if (oPriceElmt is null)
                                    {
                                        // NB 16/02/2010
                                        // Time to pull price out so we can round it, to avoid the multiple decimal place issues
                                        decimal nPrice;
                                        nPrice = Round(oItem.GetAttribute("price"), bForceRoundup: mbRoundUp);

                                        oPriceElmt = oDiscountXML.CreateElement("Item/DiscountPrice");
                                        oPriceElmt.SetAttribute("OriginalUnitPrice", nPrice.ToString());
                                        // oPriceElmt.SetAttribute("OriginalUnitPrice", oItem.GetAttribute("price"))
                                        oPriceElmt.SetAttribute("UnitPrice", nPrice.ToString());
                                        // oPriceElmt.SetAttribute("UnitPrice", oItem.GetAttribute("price"))
                                        oPriceElmt.SetAttribute("Units", oItem.GetAttribute("quantity"));
                                        oPriceElmt.SetAttribute("Total", ((double)nPrice * Convert.ToDouble(oItem.GetAttribute("quantity"))).ToString());
                                        // oPriceElmt.SetAttribute("Total", oItem.GetAttribute("price") * oItem.GetAttribute("quantity"))
                                        oPriceElmt.SetAttribute("UnitSaving", 0.ToString());
                                        oPriceElmt.SetAttribute("TotalSaving", 0.ToString());
                                        oItem.AppendChild(oPriceElmt);
                                    }
                                    nTotalItems = (int)Math.Round(nTotalItems + Convert.ToDouble(oPriceElmt.GetAttribute("Units")));
                                    nTotalItemsValue = (decimal)(nTotalItemsValue + Convert.ToDecimal(oPriceElmt.GetAttribute("UnitPrice")) * Convert.ToDecimal(oPriceElmt.GetAttribute("Units")));
                                }
                                decimal nNewPrice = 0m;


                                int nDQ = 0;
                                if (Tools.Number.IsNumeric(oDiscount.GetAttribute("nDiscountMinQuantity")))
                                    nDQ = Convert.ToInt16(oDiscount.GetAttribute("nDiscountMinQuantity"));
                                int nDT = 0;
                                if (Tools.Number.IsNumeric(oDiscount.GetAttribute("nDiscountMinPrice")))
                                    nDT = Convert.ToInt16(oDiscount.GetAttribute("nDiscountMinPrice"));
                                if (nTotalItems >= nDQ & nDQ > 0 | nTotalItemsValue >= nDT & nDT > 0)
                                {
                                    //int nDiscountedSoFar = 0;
                                    foreach (XmlElement currentOItem1 in oDiscountXML.DocumentElement.SelectNodes("Item[Discount/@nDiscountKey=" + oDiscount.GetAttribute("nDiscountKey") + "]"))
                                    {
                                        oItem = currentOItem1;
                                        // if its a percentage we can just discount them all since its a flat rate.
                                        oPriceElmt = (XmlElement)oItem.SelectSingleNode("DiscountPrice");

                                        if (Convert.ToDouble(oDiscount.GetAttribute("bDiscountIsPercent")) == 1d)
                                        {
                                            nNewPrice = Round(Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) / 100d * (100d - Convert.ToDouble(oDiscount.GetAttribute("nDiscountValue"))), bForceRoundup: mbRoundUp);
                                        }
                                        else
                                        {
                                            nNewPrice = (decimal)(Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - Convert.ToDouble(oDiscount.GetAttribute("nDiscountValue")));
                                        }

                                        var oPriceLine = oDiscountXML.CreateElement("DiscountPriceLine");
                                        nPriceCount += 1;
                                        oPriceLine.SetAttribute("nDiscountKey", oDiscount.GetAttribute("nDiscountKey"));
                                        oPriceLine.SetAttribute("PriceOrder", nPriceCount.ToString());
                                        oPriceLine.SetAttribute("UnitPrice", nNewPrice.ToString());
                                        oPriceLine.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                        oPriceLine.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitPrice")) - (double)nNewPrice).ToString());
                                        oPriceLine.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                        oPriceElmt.AppendChild(oPriceLine);

                                        // this works the overall price

                                        oPriceElmt.SetAttribute("UnitPrice", nNewPrice.ToString());
                                        oPriceElmt.SetAttribute("Total", ((double)nNewPrice * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                        oPriceElmt.SetAttribute("UnitSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("OriginalUnitPrice")) - (double)nNewPrice).ToString());
                                        oPriceElmt.SetAttribute("TotalSaving", (Convert.ToDouble(oPriceElmt.GetAttribute("UnitSaving")) * Convert.ToDouble(oPriceElmt.GetAttribute("Units"))).ToString());
                                    }
                                }
                                break;
                            }
                            nTotalItems = 0;
                            nTotalItemsValue = 0m;
                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Discount_Break Group", ex, "", "", gbDebug);
                    }
                }

                #endregion

                #region Promotional codes
                public void DisablePromotionalDiscounts()
                {
                    try
                    {
                        if (!(cPromotionalDiscounts == ","))
                        {
                            string[] oIdArr = cPromotionalDiscounts.Split(',');
                            for (int i = 0; i < oIdArr.Length; i++)
                            {
                                if (!string.IsNullOrEmpty(oIdArr[i]))
                                {
                                    myWeb.moDbHelper.setObjectStatus(Cms.dbHelper.objectTypes.CartDiscountRules, Cms.dbHelper.Status.Hidden, Convert.ToInt64(oIdArr[i]));
                                }
                            }
                        }

                        if (!(cVouchersUsed == ","))
                        {
                            string[] oIdArr = cVouchersUsed.Split(',');
                            for (int i = 0; i < oIdArr.Length; i++)
                            {
                                if (!string.IsNullOrEmpty(oIdArr[i]))
                                {
                                    myWeb.moDbHelper.UseCode(Convert.ToInt16(oIdArr[i]), myWeb.mnUserId, myCart.mnCartId);

                                }
                            }
                        }
                    }

                    catch (Exception)
                    {

                    }
                }
                #endregion

                #region Content Procedures

                public string AddDiscountCode(string sCode)
                {
                    string cProcessInfo = "AddDiscountCode";
                    string sSql;
                    var strSQL = new System.Text.StringBuilder();
                    DataSet oDs;
                    string sXmlContent;
                    var docOrder = new XmlDocument();
                    var DiscountApplyDate = DateTime.Now;
                    DataSet oDsDiscounts;
                    var doc = new XmlDocument();
                    string oDiscountMessage = "The promo code you have provided is invalid for this transaction";
                    double minimumOrderTotal = 0d;
                    double maximumOrderTotal = 0d;
                    double dMaxPrice = 0d;
                    int nDiscountQuantity = 0;
                    double itemCost = 0d;
                    //int productGroups = 0;
                    double dMinPrice = 0d;
                    int nCount = 0;
                    bool applyToTotal = false;
                    string validateShippingGroup = string.Empty;

                    string cUserGroupIds = getUserGroupIDs(); // get the user groups
                    try
                    {
                        string mcBlockCartUpdate = myCart.GetBlockCartUpdatesConfig();
                        if (myCart.mnProcessId > 4 && !string.Equals(mcBlockCartUpdate?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
                        {
                            return "";
                        }
                        
                        else if (myCart.mnCartId > 0)
                        {
                            sSql = "select * from tblCartOrder where nCartOrderKey=" + myCart.mnCartId;
                            oDs = myWeb.moDbHelper.getDataSetForUpdate(sSql, "Order", "Cart");
                            sXmlContent = oDs.Tables[0].Rows[0]["cCartXml"]?.ToString() ?? "";
                            docOrder.LoadXml(sXmlContent);
                            // Dim OrderPaymentStatus As String = docOrder.SelectSingleNode("Order").Attributes("status").Value
                            double orderTotal = Convert.ToDouble(docOrder.SelectSingleNode("Order").Attributes["total"].Value);
                            // check for quantity
                            int nItemCount = docOrder.SelectNodes("Order/Item").Count;

                            if (myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "bAllProductExcludeGroups"))
                            {
                                // ' call stored procedure else existing code.
                                // ' Passing parameter: cPromoCodeUserEntered,DiscountApplyDate,cUserGroupIds,nCartId
                                var param = new Hashtable();
                                param.Add("PromoCodeEntered", sCode);
                                param.Add("UserGroupIds", cUserGroupIds);
                                param.Add("CartOrderId", myCart.mnCartId);
                                param.Add("CartOrderDate", DiscountApplyDate);
                                oDsDiscounts = myWeb.moDbHelper.GetDataSet("spCheckDiscounts", "Discount", "Discounts", false, param, CommandType.StoredProcedure);
                            }

                            else
                            {

                                strSQL.Append("SELECT tblCartDiscountRules.nDiscountKey, tblCartDiscountRules.nDiscountForeignRef, tblCartDiscountRules.cDiscountName,  ");
                                strSQL.Append("tblCartDiscountRules.cDiscountCode, tblCartDiscountRules.bDiscountIsPercent, tblCartDiscountRules.nDiscountCompoundBehaviour,  ");
                                strSQL.Append("tblCartDiscountRules.nDiscountValue, tblCartDiscountRules.nDiscountMinPrice, tblCartDiscountRules.nDiscountMinQuantity,  ");
                                strSQL.Append("  tblCartDiscountRules.nDiscountCat, tblCartDiscountRules.cAdditionalXML, tblCartDiscountRules.nAuditId,  ");
                                strSQL.Append("tblCartDiscountRules.nDiscountCodeType, tblCartDiscountRules.cDiscountUserCode  ");
                                strSQL.Append("FROM tblCartDiscountRules  ");
                                strSQL.Append("INNER JOIN tblAudit ON tblCartDiscountRules.nAuditId = tblAudit.nAuditKey AND (tblAudit.nStatus = 1) ");
                                if (!string.IsNullOrEmpty(sCode))
                                {
                                    strSQL.Append("WHERE tblCartDiscountRules.cDiscountCode= '" + sCode + "'");
                                }
                                strSQL.Append("AND (tblAudit.dExpireDate IS NULL OR tblAudit.dExpireDate > " + sqlDate(DiscountApplyDate) + ")  ");
                                strSQL.Append("AND (tblAudit.dPublishDate IS NULL OR tblAudit.dPublishDate <= " + sqlDate(DiscountApplyDate) + ") ");


                                oDsDiscounts = myWeb.moDbHelper.GetDataSet(strSQL.ToString(), "Discount", "Discounts");
                            }

                            if (oDsDiscounts.Tables[0].Rows.Count == 0)
                            {
                                if (!string.IsNullOrEmpty(sCode))
                                {
                                    oDsDiscounts.Clear();
                                    oDsDiscounts = null;
                                    return oDiscountMessage;
                                }
                            }
                            else
                            {
                                //Code to check nUseCount against nUseLimit if UseOnce is true

                                bool hasUseCountColumn = myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "nUseCount");
                                bool hasUseLimitColumn = myWeb.moDbHelper.checkTableColumnExists("tblCartDiscountRules", "nUseLimit");                                

                                foreach (DataRow discountRow in oDsDiscounts.Tables["Discount"].Rows)
                                {
                                    int useCount = 0; int useLimit = 0;
                                    if (hasUseCountColumn && discountRow["nUseCount"] != DBNull.Value)
                                        useCount = Convert.ToInt32(discountRow["nUseCount"]);
                                    if (hasUseLimitColumn && discountRow["nUseLimit"] != DBNull.Value)
                                        useLimit = Convert.ToInt32(discountRow["nUseLimit"]);
                                    if (useLimit > 0 && useCount >= useLimit)
                                    {
                                        // This discount cannot be applied, skip it
                                        return "The promo code you have provided has already been used the maximum number of times.";
                                    }
                                }                                

                                //Add new code modifications for multiple discounts with different types like different price range.
                                bool validPromoFound = false;

                                foreach (DataRow discountRow in oDsDiscounts.Tables["Discount"].Rows)
                                {
                                    // Wrap Additional XML
                                    string additionalInfo = "<additionalXml>" + (discountRow["cAdditionalXML"]?.ToString() ?? "") + "</additionalXml>";

                                    doc.LoadXml(additionalInfo);

                                    // Initialize variables for each promo code

                                    // Parse XML values safely
                                    XmlNode nodeMin = doc.SelectSingleNode("additionalXml/nMinimumOrderValue");
                                    if (nodeMin != null && !string.IsNullOrWhiteSpace(nodeMin.InnerText))
                                    {
                                        minimumOrderTotal = Convert.ToDouble("0" + nodeMin.InnerText);
                                    }

                                    XmlNode nodeMax = doc.SelectSingleNode("additionalXml/nMaximumOrderValue");
                                    if (nodeMax != null && !string.IsNullOrWhiteSpace(nodeMax.InnerText))
                                    {
                                        maximumOrderTotal = Convert.ToDouble("0" + nodeMax.InnerText);
                                    }

                                    XmlNode nodeMaxPrice = doc.SelectSingleNode("additionalXml/nDiscountMaxPrice");
                                    if (nodeMaxPrice != null && !string.IsNullOrWhiteSpace(nodeMaxPrice.InnerText))
                                    {
                                        dMaxPrice = Convert.ToDouble("0" + nodeMaxPrice.InnerText);
                                    }

                                    XmlNode nodeApply = doc.SelectSingleNode("additionalXml/bApplyToOrder");
                                    if (nodeApply != null && !string.IsNullOrWhiteSpace(nodeApply.InnerText))
                                    {
                                        applyToTotal = Convert.ToBoolean(nodeApply.InnerText);
                                    }

                                    // If applyToTotal is true, validate order total
                                    if (applyToTotal)
                                    {
                                        if (maximumOrderTotal != 0d)
                                        {
                                            if (!(orderTotal >= minimumOrderTotal && orderTotal <= maximumOrderTotal))
                                            {
                                                continue; // Order total not in range
                                            }
                                        }
                                    }

                                    // If applyToTotal is false, validate items only
                                    if (!applyToTotal)
                                    {
                                        if (dMaxPrice != 0d)
                                        {
                                            nDiscountQuantity = Convert.ToInt16("0" + discountRow["nDiscountMinQuantity"]);
                                            dMinPrice = Convert.ToDouble("0" + discountRow["nDiscountMinPrice"]);

                                            nCount = 0;
                                            foreach (XmlNode item in docOrder.SelectNodes("Order/Item"))
                                            {
                                                itemCost = Convert.ToDouble(item.Attributes["itemTotal"].Value);
                                                if (itemCost >= dMinPrice && itemCost <= dMaxPrice)
                                                {
                                                    nCount++;
                                                }
                                            }

                                            if (nCount < nDiscountQuantity)
                                            {
                                                continue; // Not enough qualifying items
                                            }
                                        }
                                    }

                                    //If all checks pass, promo is valid
                                    validPromoFound = true;
                                }

                                // Final cleanup
                                oDsDiscounts.Clear();
                                oDsDiscounts = null;

                                // Return message if no promo applied
                                if (!validPromoFound)
                                {
                                    return oDiscountMessage;
                                }

                                // End Code Modifications

                            }
                            // myCart.moCartXml

                            foreach (DataRow oRow in oDs.Tables["Order"].Rows)
                            {

                                // load existing notes from Cart
                                sXmlContent = oRow["cClientNotes"]?.ToString() ?? "";
                                if (string.IsNullOrEmpty(sXmlContent))
                                {
                                    sXmlContent = "<Notes><PromotionalCode/></Notes>";
                                }
                                var NotesXml = new XmlDocument();
                                NotesXml.LoadXml(sXmlContent);

                                if (NotesXml.SelectSingleNode("Notes") is null)
                                {
                                    var notesElement = NotesXml.CreateElement("NoteInfo");
                                    notesElement.InnerXml = "<Notes><PromotionalCode/></Notes>";
                                    NotesXml.FirstChild.AppendChild(notesElement.FirstChild);
                                }

                                if (NotesXml.SelectSingleNode("//Notes/PromotionalCode[node()='" + sCode + "']") != null)
                                {
                                }
                                // do nothing code exists
                                else if (NotesXml.SelectSingleNode("//Notes/PromotionalCode") is null)
                                {
                                    // add another promotional code
                                    var newElmt = NotesXml.CreateElement("PromotionalCode");
                                    NotesXml.SelectSingleNode("//Notes").AppendChild(newElmt);
                                }
                                else if (string.IsNullOrEmpty(NotesXml.SelectSingleNode("//Notes/PromotionalCode").InnerText))
                                {
                                    NotesXml.SelectSingleNode("//Notes/PromotionalCode").InnerText = sCode;
                                }
                                else
                                {
                                    // add another promotional code
                                    var newElmt = NotesXml.CreateElement("PromotionalCode");
                                    NotesXml.SelectSingleNode("//Notes").AppendChild(newElmt);
                                }
                                oRow["cClientNotes"] = NotesXml.OuterXml;
                            }
                            myWeb.moDbHelper.updateDataset(ref oDs, "Order", true);
                            oDs.Clear();
                            oDs = null;

                            return sCode;
                        }

                        else
                        {

                            return "";
                        }
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "AddDiscountCode", ex, "", cProcessInfo, gbDebug);
                        return null;
                    }

                }

                public bool ValidateDiscount(double dAmount, string additionalInfo)
                {
                    string cProcessInfo = "ValidateDiscount";
                    try
                    {
                        var doc = new XmlDocument();
                        bool applyToTotal = false;
                        double minimumOrderTotal = 0d;
                        double maximumOrderTotal = 0d;
                        // Dim dMaxPrice As Double = 0
                        if (!string.IsNullOrEmpty(additionalInfo))
                        {


                            doc.LoadXml(additionalInfo);

                            if (doc.InnerXml.Contains("nMinimumOrderValue"))
                            {
                                minimumOrderTotal = Convert.ToDouble("0" + doc.SelectSingleNode("additionalXml").SelectSingleNode("nMinimumOrderValue").InnerText);
                            }
                            if (doc.InnerXml.Contains("nMaximumOrderValue"))
                            {
                                maximumOrderTotal = Convert.ToDouble("0" + doc.SelectSingleNode("additionalXml").SelectSingleNode("nMaximumOrderValue").InnerText);
                            }
                            // If (doc.InnerXml.Contains("nDiscountMaxPrice")) Then
                            // dMaxPrice = CDbl("0" & doc.SelectSingleNode("additionalXml").SelectSingleNode("nDiscountMaxPrice").InnerText)
                            // End If

                            if (doc.InnerXml.Contains("bApplyToOrder"))
                            {
                                if (string.IsNullOrEmpty(doc.SelectSingleNode("additionalXml").SelectSingleNode("bApplyToOrder").InnerText))
                                {
                                    applyToTotal = false;
                                }
                                else
                                {
                                    applyToTotal = Convert.ToBoolean(doc.SelectSingleNode("additionalXml").SelectSingleNode("bApplyToOrder").InnerText);
                                }
                                if (maximumOrderTotal != 0d)
                                {
                                    if (!(dAmount >= minimumOrderTotal & dAmount <= maximumOrderTotal))
                                    {
                                        return false;
                                    }
                                }
                                if (applyToTotal)
                                {
                                    if (maximumOrderTotal != 0d)
                                    {
                                        if (!(dAmount >= minimumOrderTotal & dAmount <= maximumOrderTotal))
                                        {
                                            return false;
                                        }
                                    }
                                    // Else
                                    // If (dMaxPrice <> 0) Then
                                    // If Not (dAmount >= dMinPrice And dAmount <= dMaxPrice) Then
                                    // Return False
                                    // End If
                                    // End If
                                }

                            }
                            return true;

                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "ValidateDiscount", ex, "", cProcessInfo, gbDebug);
                    }

                    return default;
                }

                public void getAvailableDiscounts(ref XmlElement oRootElmt)
                {
                    myWeb.PerfMon.Log("Discount", "getAvailableDiscounts");
                    if (!bIsCartOn & !bIsQuoteOn)
                        return;
                    // Gets the discounts applicable to the listed products, filtered by user
                    // and adds them under the relevant content. Will do this for both Brief and Detail
                    try
                    {
                        var strSQL = new System.Text.StringBuilder();
                        var strItemIds = new System.Text.StringBuilder();
                        string cItemIds;
                        //int nMode = 1;
                        XmlElement oDiscountElmt;
                        XmlElement oContentElmt;

                        string cContentTypes = moConfig["ProductTypes"];
                        if (string.IsNullOrEmpty(cContentTypes))
                            cContentTypes = myWeb.defaultProductTypes;
                        string cUserGroupIds = getUserGroupIDs();

                        // Get the content types that are products with discounts on this site.

                        string[] cContentTypesArray = cContentTypes.Split(',');
                        if (cContentTypesArray.Length > 0)
                        {
                            cContentTypes = "[(";
                            int i = 0;
                            foreach (string cContentType in cContentTypesArray)
                            {
                                cContentTypes += "@type='" + cContentType.Trim() + "'";
                                i = i + 1;
                                if (i < cContentTypesArray.Length)
                                {
                                    cContentTypes += " or ";
                                }
                                else
                                {
                                    // cContentTypes &= "]"
                                    cContentTypes += ") and not(ancestor::Discounts)]";
                                }
                            }
                        }
                        else
                        {
                            cContentTypes = "";
                        }

                        // Get a list of the content ID's for all products on the site
                        foreach (XmlElement currentOContentElmt in oRootElmt.SelectNodes("descendant-or-self::Content" + cContentTypes))
                        {
                            oContentElmt = currentOContentElmt;
                            if (oContentElmt.GetAttribute("id") != null)
                            {
                                strItemIds.Append(Tools.Database.SqlString(oContentElmt.GetAttribute("id").Trim()));
                                strItemIds.Append(",");
                            }
                        }
                        cItemIds = strItemIds.ToString();
                        cItemIds = cItemIds.TrimEnd(',');



                        if (!cItemIds.Equals(""))
                        {

                            strSQL.Append("SELECT tblCartDiscountRules.nDiscountKey as id, ");
                            strSQL.Append("tblCartDiscountRules.bDiscountIsPercent as isPercent, ");
                            strSQL.Append("tblCartDiscountRules.nDiscountValue as value, ");
                            strSQL.Append("tblCartDiscountRules.nDiscountCat as type, ");
                            strSQL.Append("tblCartCatProductRelations.nContentId as nContentId, ");
                            strSQL.Append("tblCartDiscountRules.nDiscountCodeType, ");
                            strSQL.Append("tblCartDiscountRules.cDiscountUserCode, ");
                            strSQL.Append("tblCartDiscountRules.cAdditionalXML ");
                            strSQL.Append("FROM tblCartCatProductRelations ");
                            strSQL.Append("INNER JOIN tblCartDiscountProdCatRelations ON tblCartCatProductRelations.nCatId = tblCartDiscountProdCatRelations.nProductCatId ");
                            strSQL.Append("INNER JOIN tblCartDiscountRules ");
                            strSQL.Append("INNER JOIN tblCartDiscountDirRelations ON tblCartDiscountRules.nDiscountKey = tblCartDiscountDirRelations.nDiscountId ");
                            strSQL.Append("INNER JOIN tblAudit ON tblCartDiscountRules.nAuditId = tblAudit.nAuditKey ON tblCartDiscountProdCatRelations.nDiscountId = tblCartDiscountRules.nDiscountKey ");
                            strSQL.Append("WHERE (tblAudit.nStatus = 1) ");
                            strSQL.Append("AND (tblAudit.dExpireDate IS NULL OR tblAudit.dExpireDate >= GETDATE())  ");
                            strSQL.Append("AND (tblAudit.dPublishDate IS NULL OR tblAudit.dPublishDate <= GETDATE()) ");
                            strSQL.Append("AND (tblCartDiscountDirRelations.nDirId IN (" + cUserGroupIds + ")) ");
                            strSQL.Append("AND (tblCartCatProductRelations.nContentId IN (" + cItemIds + ")) ");
                            strSQL.Append("AND (tblCartDiscountRules.cDiscountUserCode = '' AND  tblCartDiscountRules.nDiscountCodeType = 0) ");


                            // strSQL.Append("SELECT dr.nDiscountKey as id, dr.bDiscountIsPercent as isPercent, dr.nDiscountValue as value, dr.nDiscountCat as type, tblCartCatProductRelations.nContentId, dr.cAdditionalXML ")
                            // strSQL.Append("FROM tblCartCatProductRelations RIGHT OUTER JOIN ")
                            // strSQL.Append("tblCartDiscountProdCatRelations ON tblCartCatProductRelations.nCatId = tblCartDiscountProdCatRelations.nProductCatId RIGHT OUTER JOIN ")
                            // strSQL.Append("tblAudit RIGHT OUTER JOIN ")
                            // strSQL.Append("tblCartDiscountRules dr ON tblAudit.nAuditKey = dr.nAuditId LEFT OUTER JOIN" & _
                            // " tblCartDiscountDirRelations LEFT OUTER JOIN ")
                            // strSQL.Append("tblDirectoryRelation RIGHT OUTER JOIN ")
                            // strSQL.Append("tblDirectory ON tblDirectoryRelation.nDirParentId = tblDirectory.nDirKey ON tblCartDiscountDirRelations.nDirId = tblDirectory.nDirKey ON ")
                            // strSQL.Append("dr.nDiscountKey = tblCartDiscountDirRelations.nDiscountId ON ")
                            // strSQL.Append("tblCartDiscountProdCatRelations.nDiscountId = dr.nDiscountKey ")
                            // strSQL.Append(sSqlWhere & " ")
                            // strSQL.Append("and (tblCartCatProductRelations.nContentId IN (" & cContentIds & ")) ")
                            // strSQL.Append("and tblAudit.nStatus = 1 ")
                            // strSQL.Append("and (tblAudit.dPublishDate is null or tblAudit.dPublishDate = 0 or tblAudit.dPublishDate <= " & Protean.Tools.Database.SqlDate(Today) & " ) ")
                            // strSQL.Append("and (tblAudit.dExpireDate is null or tblAudit.dExpireDate = 0 or tblAudit.dExpireDate >= " & Protean.Tools.Database.SqlDate(Today.AddHours(23).AddMinutes(59).AddSeconds(59), True) & " ) ")
                            // strSQL.Append("AND (tr.cDiscountUserCode = '' AND  tr.nDiscountCodeType = 0) ")



                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startGetDataset");

                            string sSql = strSQL.ToString();
                            var oXML = oRootElmt.OwnerDocument.CreateElement("DiscountsRoot");

                            using (var oDS = myWeb.moDbHelper.GetDataSet(sSql, "Discount", "Discounts"))
                            {
                                myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startEndDataset");
                                if (oDS is null)
                                {
                                    return;
                                }

                                if (oDS.Tables.Count == 0)
                                    return;

                                foreach (DataColumn oDC in oDS.Tables["Discount"].Columns)
                                {
                                    if (!(oDC.ColumnName == "cAdditionalXML"))
                                        oDC.ColumnMapping = MappingType.Attribute;
                                }
                                oDS.Tables["Discount"].Columns["cAdditionalXML"].ColumnMapping = MappingType.SimpleContent;

                                myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startGetDatasetXml");

                                oXML.InnerXml = oDS.GetXml().Replace("&gt;", ">").Replace("&lt;", "<");
                            }

                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-endGetDatasetXml");


                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startIterateContentNodes");

                            // NB : 19-01-2010 - this still runs many checks for non products
                            // What does all this do? Nothing is updating the price until you buy it
                            // It should be appending discounts to the content right? Then why isn't it

                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startAddDiscountsToContent");
                            long nStep = 0L;

                            foreach (XmlElement currentODiscountElmt in oXML.SelectNodes("Discounts/Discount[not(descendant-or-self::cPromotionalCode/node()!='') or not(descendant-or-self::cPromotionalCode)]"))
                            {
                                oDiscountElmt = currentODiscountElmt;

                                string cContentId = oDiscountElmt.GetAttribute("nContentId");

                                if (!string.IsNullOrEmpty(cContentId))
                                {
                                    if (Tools.Number.IsNumeric(cContentId))
                                    {
                                        long nContentId = Convert.ToInt64(cContentId);
                                        // For Each oContentElmt In oRootElmt.SelectNodes("descendant-or-self::Content[@id=" & nContentId & "]")
                                        foreach (XmlElement currentOContentElmt1 in oRootElmt.SelectNodes("descendant-or-self::Content[@id=" + nContentId + " and not(ancestor::Discounts)]"))
                                        {
                                            oContentElmt = currentOContentElmt1;
                                            // For Each oContentElmt In oRootElmt.SelectNodes("/Page/Contents/descendant-or-self::Content[@id=" & nContentId & "]")
                                            XmlElement oTmpCheck = (XmlElement)oContentElmt.SelectSingleNode("Discount[@id=" + oDiscountElmt.GetAttribute("id") + "]");
                                            if (oTmpCheck is null)
                                            {
                                                // TS adjusted so can be added more than once
                                                oContentElmt.AppendChild(oDiscountElmt.CloneNode(true));
                                            }
                                            nStep = nStep + 1L;
                                        }
                                    }
                                }
                            }

                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-endAddDiscountsToContent-" + nStep + " Contents with Discounts Added");

                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-startCalculateDiscounts");
                            // For Each oContentElmt In oRootElmt.SelectNodes("/Page/Contents/descendant-or-self::Content")
                            foreach (XmlElement currentOContentElmt2 in oRootElmt.SelectNodes("descendant-or-self::Content[Prices/Price[@currency='" + mcCurrency + "' and node()!=''] and Discount]"))
                            {
                                oContentElmt = currentOContentElmt2;

                                string nContentId = oContentElmt.GetAttribute("id");
                                if (string.IsNullOrEmpty(nContentId))
                                    nContentId = 0.ToString();

                                // for showing basic discounts
                                //decimal nNewPrice = 0m;

                                string[] cPriceModifiers = new string[] { "Basic_Money", "Basic_Percent", "Cheapest_Free" };
                                if (!string.IsNullOrEmpty(mcPriceModOrder))
                                    cPriceModifiers = mcPriceModOrder.Split(',');
                               
                                //int nPriceCount = 0;
                                // this counts where we are on the prices, shows the order we done them in
                                for (int nI = 0; nI < cPriceModifiers.Length; nI++)
                                {
                                    switch (cPriceModifiers[nI] ?? "")
                                    {
                                        case "Basic_Money":
                                            {
                                                foreach (XmlElement currentODiscountElmt1 in oContentElmt.SelectNodes("Discount[@type=1]"))
                                                {
                                                    oDiscountElmt = currentODiscountElmt1;
                                                    if (oDiscountElmt.GetAttribute("isPercent").Equals("0"))
                                                    {
                                                        applyDiscountsToPriceXml(oContentElmt, oDiscountElmt);
                                                    }
                                                }

                                                break;
                                            }
                                        case "Basic_Percent":
                                            {
                                                foreach (XmlElement currentODiscountElmt2 in oContentElmt.SelectNodes("Discount[@type=1]"))
                                                {
                                                    oDiscountElmt = currentODiscountElmt2;
                                                    if (oDiscountElmt.GetAttribute("isPercent").Equals("1"))
                                                    {
                                                        applyDiscountsToPriceXml(oContentElmt, oDiscountElmt);
                                                    }
                                                }

                                                break;
                                            }
                                        case "Cheapest_Free":
                                            {
                                                break;
                                            }
                                            // Here we want to show the other items available with this offer... Maybe !

                                    }

                                }
                            }
                            myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-endCalculateDiscounts");
                        }
                        myWeb.PerfMon.Log("Discount", "getAvailableDiscounts-endIterateContentNodes");
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "getAvailableDiscounts", ex, "", "", gbDebug);
                    }
                    finally
                    {
                        myWeb.moDbHelper.CloseConnection();
                    }
                }

                /// <summary>
                /// Returns an XML contain information about all of the discounts on the site.
                /// Only used to inumberate discounts to display to customers. 
                /// WE DO NOT WANT TO CALL THIS ON EVERY PAGE as it suffers from poor performance once a lot of discounts are enabled.
                /// </summary>
                /// <param name="PageElmt"></param>
                /// <remarks></remarks>
                public virtual void getDiscountXML(ref XmlElement PageElmt)
                {
                    myWeb.PerfMon.Log("Discount", "start-getDiscountXML");
                    if (!bIsCartOn & !bIsQuoteOn)
                        return;
                    try
                    {
                        int nDiscountID = 0;
                        if (Tools.Number.IsNumeric(myWeb.moRequest.QueryString["DiscountID"]))
                            nDiscountID = Convert.ToInt16(myWeb.moRequest.QueryString["DiscountID"]);
                        string sSQL;
                        DataSet oDS;
                        var oDiscounts = PageElmt.OwnerDocument.CreateElement("Discounts");
                        var oContent = PageElmt.OwnerDocument.CreateElement("Contents");
                        // get the discounts
                        sSQL = "SELECT dr.nDiscountKey as id, dr.cDiscountName as name, dr.cDiscountCode as code, dr.bDiscountIsPercent as isPercent, dr.nDiscountValue as value, dr.nDiscountMinPrice as minPrice, dr.nDiscountMinQuantity as minQty, dr.nDiscountCat as type, dr.cAdditionalXML" + " FROM tblAudit RIGHT OUTER JOIN" + " tblCartDiscountRules dr ON tblAudit.nAuditKey = dr.nAuditId LEFT OUTER JOIN" + " tblCartDiscountDirRelations LEFT OUTER JOIN" + " tblDirectoryRelation RIGHT OUTER JOIN" + " tblDirectory ON tblDirectoryRelation.nDirParentId = tblDirectory.nDirKey ON tblCartDiscountDirRelations.nDirId = tblDirectory.nDirKey ON " + " dr.nDiscountKey = tblCartDiscountDirRelations.nDiscountId" + " WHERE (tblDirectoryRelation.nDirChildId = " + myWeb.mnUserId + " OR" + " tblDirectoryRelation.nDirChildId IS NULL) AND (tblAudit.nStatus = 1) AND (tblAudit.dPublishDate IS NULL OR" + " tblAudit.dPublishDate = 0 OR" + " tblAudit.dPublishDate <= " + Tools.Database.SqlDate(DateTime.Now) + ") AND (tblAudit.dExpireDate IS NULL OR" + " tblAudit.dExpireDate = 0 Or tblAudit.dExpireDate >= " + Tools.Database.SqlDate(DateTime.Now) + ")";
                        if (nDiscountID > 0)
                        {
                            sSQL += " AND dr.nDiscountKey = " + nDiscountID;
                        }
                        oDS = myWeb.moDbHelper.GetDataSet(sSQL, "Discount", "Discounts");
                        myWeb.PerfMon.Log("Discount", "getDiscountXML-gotDiscounts");
                        foreach (DataColumn oDC in oDS.Tables["Discount"].Columns)
                            oDC.ColumnMapping = MappingType.Attribute;
                        oDS.Tables["Discount"].Columns["cAdditionalXML"].ColumnMapping = MappingType.SimpleContent;

                        oDiscounts.InnerXml = oDS.GetXml().Replace("&gt;", ">").Replace("&lt;", "<");
                        oDiscounts = (XmlElement)oDiscounts.FirstChild;
                        // now the contents

                        // TS modified to only pull in contents with currently active discounts

                        sSQL = "SELECT c.nContentKey AS id," + " dbo.fxn_getContentParents(c.nContentKey) as parId " + " , c.cContentForiegnRef AS ref, c.cContentName AS name, " + " c.cContentSchemaName AS type, c.cContentXmlBrief AS content, a.nStatus AS status, a.dPublishDate AS publish, a.dExpireDate AS expire, a.nInsertDirId as owner, " + " pcr.nDiscountId" + " FROM tblContent c INNER JOIN" + " tblAudit a ON c.nAuditId = a.nAuditKey INNER JOIN" + " tblCartCatProductRelations ON c.nContentKey = tblCartCatProductRelations.nContentId INNER JOIN" + " tblCartDiscountProdCatRelations pcr ON tblCartCatProductRelations.nCatId = pcr.nProductCatId" + " INNER JOIN tblCartDiscountRules d ON pcr.nDiscountId  = d.nDiscountKey" + " INNER JOIN tblAudit da ON d.nAuditId = da.nAuditKey " + " WHERE (a.nStatus = 1) AND (a.dPublishDate IS NULL OR" + " a.dPublishDate = 0 OR" + " a.dPublishDate <= " + Tools.Database.SqlDate(DateTime.Now) + ") AND (a.dExpireDate IS NULL OR" + " a.dExpireDate = 0 OR" + " a.dExpireDate >= " + Tools.Database.SqlDate(DateTime.Now) + ")" + " AND (da.nStatus = 1) AND (da.dPublishDate IS NULL OR" + " da.dPublishDate = 0 OR" + " da.dPublishDate <= " + Tools.Database.SqlDate(DateTime.Now) + ") AND (da.dExpireDate IS NULL OR" + " da.dExpireDate = 0 OR" + " da.dExpireDate >= " + Tools.Database.SqlDate(DateTime.Now) + ")";
                        oDS = new DataSet();
                        oDS = myWeb.moDbHelper.GetDataSet(sSQL, "Content", "Contents");
                        myWeb.PerfMon.Log("Discount", "getDiscountXML-gotContent");
                        oDS.Tables[0].Columns["nDiscountId"].ColumnMapping = MappingType.Attribute;
                        // now to add them to discounts 

                        DateTime? argdExpireDate = DateTime.Parse("0001-01-01");
                        DateTime? argdUpdateDate = DateTime.Parse("0001-01-01");
                        myWeb.moDbHelper.AddDataSetToContent(ref oDS, ref oContent, dExpireDate: ref argdExpireDate, dUpdateDate: ref argdUpdateDate, (long)myWeb.mnPageId, true, "", false);

                        myWeb.PerfMon.Log("Discount", "getDiscountXML-appendStart");
                        XmlElement oDisc;

                        int appendCount = 0;

                        foreach (XmlElement oTmp in oContent.SelectNodes("Content"))
                        {
                            // oTmp.InnerText = Replace(Replace(oTmp.InnerText, "&gt;", ">"), "&lt;", "<")
                            int nDiscID = Convert.ToInt16(oTmp.GetAttribute("nDiscountId"));
                            oDisc = (XmlElement)oDiscounts.SelectSingleNode("Discount[@id=" + nDiscID + "]");
                            if (oDisc != null)
                            {
                                if (oDisc.SelectSingleNode("Content[@id=" + oTmp.GetAttribute("id") + "]") is null)
                                {
                                    oDisc.AppendChild(oDisc.OwnerDocument.ImportNode(oTmp.CloneNode(true), true));
                                }
                            }
                            appendCount = appendCount + 1;
                        }
                        myWeb.PerfMon.Log("Discount", "getDiscountXML appended " + appendCount + " Items");

                        myWeb.PerfMon.Log("Discount", "end-getDiscountXML");
                        PageElmt.AppendChild(oDiscounts);
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "returnDocumentFromItem", ex, "", "", gbDebug);
                    }
                }

                public string RemoveDiscountCode()
                {
                    string cProcessInfo = "RemoveDiscountCode";
                    string sSql;
                    DataSet oDs;
                    string sPromoCode = "";
                    try
                    {
                        string mcBlockCartUpdate = myCart.GetBlockCartUpdatesConfig();
                        if (myCart.mnProcessId > 4 && !string.Equals(mcBlockCartUpdate?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
                        {
                            return "";
                        }
                        else
                        {
                            // myCart.moCartXml
                            if (myCart.mnCartId > 0)
                            {
                                sSql = "select * from tblCartOrder where nCartOrderKey=" + myCart.mnCartId;
                                oDs = myWeb.moDbHelper.getDataSetForUpdate(sSql, "Order", "Cart");
                                XmlElement xmlNotes = null;
                                XmlElement xmlPromo = null;
                                var xmlDoc = new XmlDocument();

                                foreach (DataRow oRow in oDs.Tables["Order"].Rows)
                                {
                                    if (oRow["cClientNotes"] != DBNull.Value && !string.IsNullOrEmpty(oRow["cClientNotes"].ToString()))
                                    {
                                        try
                                        {
                                            xmlDoc.LoadXml(Convert.ToString(oRow["cClientNotes"]));
                                        }
                                        catch {
                                            xmlDoc.LoadXml("<Notes><Notes>" + Convert.ToString(oRow["cClientNotes"]) + "</Notes><PromotionalCode/></Notes>");
                                        }
                                        xmlPromo = (XmlElement)xmlDoc.SelectSingleNode("Notes/PromotionalCode");
                                    }
                                    oRow["cClientNotes"] = null;
                                }
                                myWeb.moDbHelper.updateDataset(ref oDs, "Order", true);
                                oDs.Clear();
                                oDs = null;
                                if (xmlNotes != null)
                                {
                                    sPromoCode = xmlPromo.InnerText;
                                }

                                UpdatePackagingforRemovePromoCode(myCart.mnCartId, sPromoCode);
                            }
                            return "";
                        }
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "RemoveDiscountCode", ex, "", cProcessInfo, gbDebug);
                        return null;
                    }

                }

                // update packaging from giftbox to standard when removing promocode
                public void UpdatePackagingforRemovePromoCode(long CartId, string sPromoCode)
                {
                    try
                    {
                        string sSQL = string.Empty;
                        string sValidtoremove = string.Empty;
                        if (!string.IsNullOrEmpty(sPromoCode))
                        {
                            sSQL = "select nDiscountKey from tblCartDiscountRules where cDiscountCode = '" + sPromoCode + "' and cAdditionalXML like '%<bFreeGiftBox>True</bFreeGiftBox>%'";
                            sValidtoremove = myWeb.moDbHelper.ExeProcessSqlScalar(sSQL);
                        }

                        if (!string.IsNullOrEmpty(sValidtoremove))
                        {
                            if (moConfig["DefaultPack"] != null & moConfig["GiftPack"] != null)
                            {
                                sSQL = "";
                                sSQL = "update tblcartitem set cItemName = '" + moConfig["DefaultPack"] + "', nPrice = 0.00 where nParentId != 0 and  cItemName = '" + moConfig["GiftPack"] + "' and nCartOrderId =" + CartId.ToString();
                                myWeb.moDbHelper.ExeProcessSql(sSQL);
                            }
                        }
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "UpdatePackagingforRemovePromoCode", ex, "", "", gbDebug);
                    }
                }
                #endregion

                #region Copied Cart Functions

                // to use for contentprices

                public double getProductPricesByXml_OLD(string cXml)
                {
                    double getProductPricesByXml_OLDRet = default;
                    myWeb.PerfMon.Log("Discount", "getProductPricesByXml");
                    string cGroupXPath = "";
                    var oProd = myWeb.moPageXml.CreateNode(XmlNodeType.Document, "", "product");
                    XmlNodeList oPrices;
                    XmlNode oDefaultPrice;
                    double nPrice = 0.0d;
                    string cProcessInfo = "";
                    try
                    {
                        // Load product xml
                        oProd.InnerXml = cXml;
                        // Get the Default Price - note if it does not exist, then this is menaingless.
                        oDefaultPrice = oProd.SelectSingleNode("Content/Prices/Default");
                        // If logged on we need to search prices by group, otherwise use the default value.
                        if (myWeb.mnUserId > 0)
                        {
                            // Define the group xpath
                            if (!string.IsNullOrEmpty(mcGroups))
                            {
                                string sGroups = mcGroups;
                                sGroups = sGroups.Replace(" ", "_");
                                cGroupXPath = "[self::" + sGroups.Replace(",", " or self::") + "]";
                                // Get the prices
                                oPrices = oProd.SelectNodes("Content/Prices/*" + cGroupXPath);
                                if (oDefaultPrice != null)
                                {
                                    // Get the minimum price on offer
                                    foreach (XmlNode oPrice in oPrices)
                                    {
                                        if (Tools.Number.IsNumeric(oPrice.InnerText))
                                        {
                                            if (Convert.ToDouble(oPrice.InnerText) < nPrice & Convert.ToDouble(oPrice.InnerText) > 0d | nPrice == 0d)
                                                nPrice = Convert.ToDouble(oPrice.InnerText);
                                        }
                                    }
                                }
                            }
                        }
                        // Not logged on - ensure that the default price is returned, if applicable.
                        else if (oDefaultPrice != null)
                        {
                            if (Tools.Number.IsNumeric(oDefaultPrice.InnerText))
                                nPrice = Convert.ToDouble(oDefaultPrice.InnerText);
                        }
                        if (nPrice == 0d)
                        {

                            string cCur = Convert.ToString(myWeb.moSession["cCurrency"]); // moCartConfig("Currency")
                            if (string.IsNullOrEmpty(cCur))
                                cCur = "GBP";

                            foreach (XmlElement oPriceElmt in oProd.SelectNodes("Content/Prices/Price"))
                            {
                                if ((oPriceElmt.GetAttribute("currency") ?? "") == (cCur ?? ""))
                                {
                                    string cPrice = oPriceElmt.InnerText;
                                    if (Tools.Number.IsNumeric(cPrice))
                                        nPrice = Convert.ToDouble(cPrice);
                                    break;
                                }
                            }
                        }
                        getProductPricesByXml_OLDRet = nPrice;
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "getProductPricesByXml", ex, "", cProcessInfo, gbDebug);
                    }

                    return getProductPricesByXml_OLDRet;
                }

                public double getProductPricesByXml(string cXml)
                {
                    myWeb.PerfMon.Log("Cart", "getProductPricesByXml");
                    string cGroupXPath = string.Empty;
                    var oProd = myWeb.moPageXml.CreateNode(XmlNodeType.Document, "", "product");
                    XmlNode oDefaultPrice;

                    try
                    {
                        // Load product xml
                        oProd.InnerXml = cXml;
                        // Get the Default Price - note if it does not exist, then this is menaingless.
                        oDefaultPrice = oProd.SelectSingleNode("Content/Prices/Price[@default='true']");
                        // here we are checking if the price is the correct currency
                        // then if we are logged in we will also check if it belongs to
                        // one of the user's groups, just looking for 
                        string cGroups = mcGroups;
                        if (string.IsNullOrEmpty(cGroups))
                            cGroups += "default,all,Standard,standard";
                        else
                            cGroups += ",default,all,Standard,standard";
                        cGroups = " and ( contains(@validGroup,'" + cGroups.Replace(",", "') or contains(@validGroup,'") + "')";
                        cGroups += "') or not(@validGroup) or @validGroup='')";

                        if (string.IsNullOrEmpty(myWeb.moSession["mcCurrency"] as string))
                        {
                            myWeb.moSession["mcCurrency"] = moCartConfig["currency"];
                        }

                        if (string.IsNullOrEmpty(myWeb.moSession["mcCurrency"] as string))
                        {
                            myWeb.moSession["mcCurrency"] = "GBP";
                        }

                        string cxpath = "Content/Prices/Price[(@currency='"
                 + (myWeb.moSession["mcCurrency"]?.ToString() ?? "")
                 + "') " + cGroups + " ][1]";

                        XmlElement oThePrice = (XmlElement)oDefaultPrice;
                        double nPrice = 0.0d;
                        foreach (XmlElement oPNode in oProd.SelectNodes(cxpath))
                        {
                            if (oThePrice != null)
                            {
                                if (Tools.Number.IsNumeric(oThePrice.InnerText))
                                {
                                    if (Convert.ToDouble(oPNode.InnerText) < Convert.ToDouble(oThePrice.InnerText))
                                    {
                                        oThePrice = oPNode;
                                        nPrice = Convert.ToDouble(oThePrice.InnerText);
                                    }
                                }
                                else
                                {
                                    oThePrice = oPNode;
                                    nPrice = Convert.ToDouble(oThePrice.InnerText);
                                }
                            }
                            else
                            {
                                oThePrice = oPNode;
                                if (Tools.Number.IsNumeric(oThePrice.InnerText))
                                {
                                    nPrice = Convert.ToDouble(oThePrice.InnerText);
                                }
                            }
                        }

                        return nPrice;
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "getProductPricesByXml", ex, "", "", gbDebug);
                    }

                    return default;

                }

                private void applyDiscountsToPriceXml(XmlElement oContentElmt, XmlElement oDiscountElmt)
                {

                    try
                    {
                        // myWeb.PerfMon.Log("Cart", "applyDiscountsToPriceXml")

                        string cGroups = mcGroups;
                        if (string.IsNullOrEmpty(cGroups))
                            cGroups += "default,all,Standard,standard";
                        else
                            cGroups += ",default,all,Standard,standard";
                        string cGroupsXp;
                        cGroupsXp = " and ( contains(@validGroup,'" + cGroups.Replace(",", "') or contains(@validGroup,'") + "')";
                        cGroupsXp += "') or not(@validGroup) or @validGroup='')";

                        cGroupsXp = "";

                        // Dim cxpath As String = "Prices/Price[@currency='" & mcCurrency & "' " & cGroupsXp & " ]"

                        string cxpath = "Prices/Price[@currency='" + mcCurrency + "' and node()!='' " + cGroupsXp + " ]";



                        foreach (XmlElement oPNode in oContentElmt.SelectNodes(cxpath))
                        {

                            if (oPNode.GetAttribute("originalPrice").Equals(""))
                            {
                                oPNode.SetAttribute("originalPrice", oPNode.InnerText);
                                // End If
                            }

                            if (oDiscountElmt.GetAttribute("isPercent").Equals("0"))
                            {
                                if (!string.IsNullOrEmpty(oDiscountElmt.GetAttribute("value")))
                                {
                                    // Check it allows strings to be used here
                                    if (!oPNode.InnerText.Equals(""))
                                    {
                                        if (Tools.Number.IsNumeric(oPNode.InnerText))
                                        {
                                            oPNode.InnerText = Round(Convert.ToDouble(oPNode.InnerText) - Convert.ToDouble(oDiscountElmt.GetAttribute("value")), bForceRoundup: mbRoundUp).ToString();
                                            oDiscountElmt.SetAttribute("saving", Round(Convert.ToDouble(oDiscountElmt.GetAttribute("value")), bForceRoundup: mbRoundUp).ToString());

                                        }
                                    }
                                }
                            }
                            else if (oDiscountElmt.GetAttribute("isPercent").Equals("1"))
                            {
                                if (!string.IsNullOrEmpty(oDiscountElmt.GetAttribute("value")))
                                {
                                    if (!oPNode.InnerText.Equals(""))
                                    {
                                        if (Tools.Number.IsNumeric(oPNode.InnerText))
                                        {
                                            oPNode.InnerText = Round(Convert.ToDouble(oPNode.InnerText) - Convert.ToDouble(oPNode.InnerText) / 100d * Convert.ToDouble(oDiscountElmt.GetAttribute("value")), bForceRoundup: mbRoundUp).ToString();
                                            oDiscountElmt.SetAttribute("saving", Round(Convert.ToDouble(oPNode.InnerText) / 100d * Convert.ToDouble(oDiscountElmt.GetAttribute("value")), bForceRoundup: mbRoundUp).ToString());
                                        }
                                    }
                                }
                            }

                        }
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "applyDiscountsToPriceXml", ex, "", "", gbDebug);
                    }
                }


                public string getGroupsByName()
                {
                    myWeb.PerfMon.Log("Discount", "getGroupsByName");
                    string cReturn = "";
                    DataSet oDs;
                    string cProcessInfo = "";
                    try
                    {
                        myWeb.PerfMon.Log("Discount", "getGroupsByName-start");
                        if (myWeb.mnUserId > 0)
                        {
                            oDs = myWeb.moDbHelper.GetDataSet("select * from tblDirectory g inner join tblDirectoryRelation r on g.nDirKey = r.nDirParentId where r.nDirChildId = " + myWeb.mnUserId, "Groups");
                            if (oDs.Tables["Groups"].Rows.Count > 0)
                            {
                                foreach (DataRow oDr in oDs.Tables["Groups"].Rows)
                                {
                                    cReturn += "," + (oDr["cDirName"]?.ToString() ?? "");
                                }
                                cReturn = cReturn.Length > 1 ? cReturn.Substring(1) : "";
                            }
                        }
                        myWeb.PerfMon.Log("Discount", "getGroupsByName-end");
                        return cReturn;
                    }
                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "getGroupsByName", ex, "", cProcessInfo, gbDebug);
                        return null;
                    }
                }

                #endregion

                #region IDisposable Implementation

                private bool disposedValue = false; // To detect redundant calls

                // IDisposable
                protected virtual void Dispose(bool disposing)
                {
                    if (!disposedValue)
                    {
                        if (disposing)
                        {
                            try
                            {
                                // ====================
                                // NULL OUT REFERENCES (NOT OWNED - DO NOT DISPOSE)
                                // ====================

                                // myWeb is owned by parent/caller, just clear reference
                                myWeb = null;

                                // myCart is owned by parent/caller, just clear reference
                                myCart = null;

                                // Configuration references (owned by parent)
                                moCartConfig = null;
                                moConfig = null;

                                // Clear string collections
                                cPromotionalDiscounts = ",";
                                cVouchersUsed = ",";
                                mcGroups = null;
                                mcCurrency = null;
                                mcPriceModOrder = null;
                                mcUnitModOrder = null;

                                // Reset flags
                                bHasPromotionalDiscounts = false;
                            }
                            catch (Exception ex)
                            {
                                // Log disposal errors but don't throw
                                System.Diagnostics.Debug.WriteLine(
                                    $"Error in Discount.Dispose: {ex.Message}");
                            }
                        }

                        // Free unmanaged resources (if any)

                        disposedValue = true;
                    }
                }

                // Public Dispose method
                public void Dispose()
                {
                    Dispose(true);
                    GC.SuppressFinalize(this);
                }

                // Helper method to prevent use after disposal
                protected void ThrowIfDisposed()
                {
                    if (disposedValue)
                    {
                        throw new ObjectDisposedException(GetType().Name);
                    }
                }

                #endregion

                ~Discount()
                {
                    Dispose(false);
                }
            }
        }
    }
}