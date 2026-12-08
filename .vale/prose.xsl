<?xml version="1.0" encoding="utf-8"?>
<!--
  For Vale (see .vale.ini): the prose in this repository's XML, as HTML. About.xml gives the mod's name and
  description, a translation file each string; Defs and Patches give nothing. URLs (bare in About.xml's plain-text
  description) become code, which Vale skips.
-->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:str="http://exslt.org/strings"
                extension-element-prefixes="str">
  <xsl:output method="html" encoding="utf-8"/>
  <xsl:template match="/">
    <html><body><xsl:apply-templates select="/ModMetaData/name | /ModMetaData/description | /LanguageData/*"/></body></html>
  </xsl:template>
  <xsl:template match="*">
    <p>
      <xsl:for-each select="str:tokenize(., ' &#9;&#10;&#13;')">
        <xsl:choose>
          <xsl:when test="starts-with(., 'http://') or starts-with(., 'https://')"><code><xsl:value-of select="."/></code></xsl:when>
          <xsl:otherwise><xsl:value-of select="."/></xsl:otherwise>
        </xsl:choose>
        <xsl:text> </xsl:text>
      </xsl:for-each>
    </p>
  </xsl:template>
</xsl:stylesheet>
