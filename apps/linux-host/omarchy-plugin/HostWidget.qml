import QtQuick
import Quickshell
import Quickshell.Io
import qs.Commons
import qs.Commons as Commons
import qs.Ui

BarWidget {
  id: root
  moduleName: "po-link.host"
  implicitWidth: barButton.implicitWidth
  implicitHeight: barButton.implicitHeight

  property bool popupOpen: false
  readonly property bool opened: popupOpen
  property string hostState: "checking"
  property string publication: "checking"
  property string clipboardState: "checking"
  property string filesState: "checking"
  property string filesTransfer: "idle"
  property int filesPercent: 0
  readonly property bool filesTransferring: filesTransfer === "sending" || filesTransfer === "receiving"
  property string confirmation: ""
  property bool actionFailed: false
  readonly property bool serviceActive: hostState === "ready" || hostState === "linked" || hostState === "unavailable" || hostState === "waiting"
  readonly property bool actionBusy: actionProcess.running
  readonly property bool canChangeService: !actionBusy && hostState !== "checking" && hostState !== "transition"
  readonly property string controlScript: decodeURIComponent(Qt.resolvedUrl("host-control.sh").toString().replace(/^file:\/\//, ""))

  Translations { id: strings; directory: Qt.resolvedUrl("i18n") }

  function open() {
    confirmation = ""
    actionFailed = false
    popupOpen = true
    refresh()
  }
  function close() { popupOpen = false; confirmation = "" }
  function refresh() {
    if (!statusProcess.running && !actionProcess.running) statusProcess.running = true
    if (!publicationProcess.running && !actionProcess.running) publicationProcess.running = true
    if (!clipboardProcess.running && !actionProcess.running && root.hostState === "linked") clipboardProcess.running = true
    if (!filesProcess.running && !actionProcess.running && root.hostState === "linked") filesProcess.running = true
  }
  function runAction(action) {
    if (actionProcess.running || ["start", "stop", "revoke", "publish", "hide", "clipboard-enable", "clipboard-disable", "clipboard-files-enable", "clipboard-files-disable", "clipboard-files-cancel"].indexOf(action) < 0) return
    confirmation = ""
    actionFailed = false
    actionProcess.command = ["/usr/bin/bash", root.controlScript, action]
    actionProcess.running = true
  }
  // Only accept a fixed vocabulary; process/network-derived text is never shown.
  function acceptStatus(value, code) {
    var normalized = String(value).trim()
    hostState = code === 0 && ["ready", "linked", "stopped", "transition", "unavailable", "waiting", "error"].indexOf(normalized) >= 0 ? normalized : "error"
  }

  Process {
    id: statusProcess
    command: ["/usr/bin/bash", root.controlScript, "status"]
    stdout: StdioCollector { id: statusOutput; waitForEnd: true }
    onExited: function(code) {
      root.acceptStatus(statusOutput.text, code)
      if (root.hostState === "linked" && !clipboardProcess.running && !actionProcess.running) clipboardProcess.running = true
      else if (root.hostState !== "linked") root.clipboardState = "checking"
      if (root.hostState === "linked" && !filesProcess.running && !actionProcess.running) filesProcess.running = true
      else if (root.hostState !== "linked") root.filesState = "checking"
    }
  }
  Process {
    id: publicationProcess
    command: ["/usr/bin/bash", root.controlScript, "publication"]
    stdout: StdioCollector { id: publicationOutput; waitForEnd: true }
    onExited: function(code) {
      var value = String(publicationOutput.text).trim()
      root.publication = code === 0 && ["published", "hidden"].indexOf(value) >= 0 ? value : "checking"
    }
  }
  Process {
    id: clipboardProcess
    command: ["/usr/bin/bash", root.controlScript, "clipboard-status"]
    stdout: StdioCollector { id: clipboardOutput; waitForEnd: true }
    onExited: function(code) {
      var value = String(clipboardOutput.text).trim()
      root.clipboardState = code === 0 && ["clipboard-on", "clipboard-off"].indexOf(value) >= 0 ? value : "checking"
    }
  }
  Process {
    id: filesProcess
    command: ["/usr/bin/bash", root.controlScript, "clipboard-files-status"]
    stdout: StdioCollector { id: filesOutput; waitForEnd: true }
    onExited: function(code) {
      var fields = String(filesOutput.text).trim().split("|")
      var percent = Number(fields[2])
      var valid = code === 0 && fields.length === 3 && ["files-on", "files-off"].indexOf(fields[0]) >= 0 && ["idle", "sending", "receiving", "ready", "sent", "cancelled", "capacity", "rejected", "invalid_selection", "error"].indexOf(fields[1]) >= 0 && Number.isInteger(percent) && percent >= 0 && percent <= 100
      root.filesState = valid ? fields[0] : "checking"
      root.filesTransfer = valid ? fields[1] : "idle"
      root.filesPercent = valid ? percent : 0
    }
  }
  Process {
    id: actionProcess
    onExited: function(code) {
      root.actionFailed = code !== 0
      Qt.callLater(root.refresh)
    }
  }
  // Status checks are local and only repeat while the panel is open.
  Timer {
    interval: 2500
    repeat: true
    running: root.popupOpen
    onTriggered: root.refresh()
  }

  WidgetButton {
    id: barButton
    anchors.fill: parent
    bar: root.bar
    hasVisualContent: true
    labelVisible: false
    fixedWidth: root.vertical ? root.barSize : Style.bar.iconSlot
    fixedHeight: root.vertical ? Style.bar.iconSlot : root.barSize
    tooltipText: "po-link"
    onPressed: function(button) {
      if (button === Qt.LeftButton) root.popupOpen ? root.close() : root.open()
    }
    Image {
      anchors.centerIn: parent
      width: Math.min(root.barSize - Style.space(4), Style.space(23))
      height: width
      source: Qt.resolvedUrl("icon.png")
      fillMode: Image.PreserveAspectFit
      mipmap: true
      scale: barButton.pressScale
    }
  }

  PopupCard {
    id: popup
    anchorItem: root
    bar: root.bar
    owner: root
    open: root.popupOpen
    contentWidth: popup.fittedContentWidth(Style.space(300))
    contentHeight: popup.fittedContentHeight(body.implicitHeight)

    Column {
      id: body
      width: parent.width
      spacing: Style.space(10)

      Row {
        width: parent.width
        spacing: Style.space(9)
        Image {
          width: Style.space(34); height: width
          source: Qt.resolvedUrl("icon.png")
          fillMode: Image.PreserveAspectFit
          anchors.verticalCenter: parent.verticalCenter
        }
        Column {
          spacing: Style.space(2)
          anchors.verticalCenter: parent.verticalCenter
          Text {
            textFormat: Text.PlainText
            text: "po-link"
            color: Commons.Color.popups.text
            font.family: Style.font.family
            font.pixelSize: Style.font.subtitle
            font.bold: true
          }
          Row {
            spacing: Style.space(5)
            Rectangle {
              width: Style.space(7); height: width; radius: width / 2
              anchors.verticalCenter: parent.verticalCenter
              color: root.hostState === "ready" || root.hostState === "linked" ? Commons.Color.accent : root.hostState === "error" ? Commons.Color.urgent : Commons.Color.muted
            }
            Text {
              textFormat: Text.PlainText
              text: strings.t(root.hostState)
              color: Commons.Color.popups.text
              font.family: Style.font.family
              font.pixelSize: Style.font.body
            }
          }
        }
      }

      Text {
        width: parent.width
        textFormat: Text.PlainText
        text: root.hostState === "linked" ? strings.t("linkedDetail") : root.hostState === "ready" ? strings.t("readyDetail") : root.hostState === "stopped" ? strings.t("stoppedDetail") : root.hostState === "unavailable" ? strings.t("unavailableDetail") : root.hostState === "error" ? strings.t("errorDetail") : root.hostState === "waiting" ? strings.t("waitingDetail") : ""
        visible: text !== ""
        wrapMode: Text.WordWrap
        color: Commons.Color.popups.text
        font.family: Style.font.family
        font.pixelSize: Style.font.body
      }

      Column {
        width: parent.width
        spacing: Style.space(6)
        visible: root.confirmation === ""
        Button {
          width: parent.width
          enabled: root.canChangeService
          bordered: true
          text: root.actionBusy ? strings.t("working") : strings.t(root.serviceActive ? "stop" : "start")
          onClicked: {
            if (root.hostState === "linked") root.confirmation = "stop"
            else root.runAction(root.serviceActive ? "stop" : "start")
          }
        }
        Text {
          width: parent.width
          visible: root.hostState === "ready" || root.hostState === "linked"
          text: strings.t(root.publication)
          textFormat: Text.PlainText
          color: Commons.Color.popups.text
          font.family: Style.font.family
          font.pixelSize: Style.font.body
          wrapMode: Text.WordWrap
        }
        Button {
          width: parent.width
          visible: root.hostState === "ready" || root.hostState === "linked"
          enabled: !root.actionBusy && root.publication !== "checking"
          bordered: true
          text: strings.t(root.publication === "published" ? "hide" : "publish")
          onClicked: root.runAction(root.publication === "published" ? "hide" : "publish")
        }
        Text {
          width: parent.width
          visible: root.hostState === "linked"
          text: strings.t(root.clipboardState)
          textFormat: Text.PlainText
          color: Commons.Color.popups.text
          font.family: Style.font.family
          font.pixelSize: Style.font.body
          wrapMode: Text.WordWrap
        }
        Button {
          width: parent.width
          visible: root.hostState === "linked"
          enabled: !root.actionBusy && root.clipboardState !== "checking"
          bordered: true
          text: strings.t(root.clipboardState === "clipboard-on" ? "clipboardDisable" : "clipboardEnable")
          onClicked: root.runAction(root.clipboardState === "clipboard-on" ? "clipboard-disable" : "clipboard-enable")
        }
        Text {
          width: parent.width
          visible: root.hostState === "linked" && root.clipboardState === "clipboard-on" && root.filesState !== "checking"
          text: strings.t(root.filesState)
          textFormat: Text.PlainText
          color: Commons.Color.popups.text
          font.family: Style.font.family
          font.pixelSize: Style.font.body
          wrapMode: Text.WordWrap
        }
        Text {
          width: parent.width
          visible: root.hostState === "linked" && root.filesState === "files-on" && root.filesTransfer !== "idle"
          text: strings.t("files-" + root.filesTransfer) + (root.filesTransferring ? " " + root.filesPercent + "%" : "")
          textFormat: Text.PlainText
          color: Commons.Color.popups.text
          font.family: Style.font.family
          font.pixelSize: Style.font.body
          wrapMode: Text.WordWrap
        }
        Button {
          width: parent.width
          visible: root.hostState === "linked" && root.clipboardState === "clipboard-on" && root.filesState !== "checking"
          enabled: !root.actionBusy
          bordered: true
          text: strings.t(root.filesState === "files-on" ? "filesDisable" : "filesEnable")
          onClicked: root.runAction(root.filesState === "files-on" ? "clipboard-files-disable" : "clipboard-files-enable")
        }
        Button {
          width: parent.width
          visible: root.hostState === "linked" && root.filesState === "files-on" && root.filesTransferring
          enabled: !root.actionBusy
          bordered: true
          text: strings.t("filesCancel")
          onClicked: root.runAction("clipboard-files-cancel")
        }
        Button {
          width: parent.width
          visible: root.hostState === "linked"
          enabled: !root.actionBusy
          bordered: true
          foreground: Commons.Color.urgent
          text: strings.t("revoke")
          onClicked: root.confirmation = "revoke"
        }
      }

      Column {
        width: parent.width
        spacing: Style.space(6)
        visible: root.confirmation !== ""
        Text {
          width: parent.width
          textFormat: Text.PlainText
          text: strings.t(root.confirmation === "stop" ? "confirmStop" : "confirmRevoke")
          wrapMode: Text.WordWrap
          color: Commons.Color.popups.text
          font.family: Style.font.family
          font.pixelSize: Style.font.body
        }
        Row {
          width: parent.width
          spacing: Style.space(6)
          Button {
            width: (parent.width - parent.spacing) / 2
            text: strings.t("cancel")
            bordered: true
            onClicked: root.confirmation = ""
          }
          Button {
            width: (parent.width - parent.spacing) / 2
            text: strings.t("confirm")
            bordered: true
            foreground: Commons.Color.urgent
            onClicked: root.runAction(root.confirmation)
          }
        }
      }

      Text {
        width: parent.width
        visible: root.actionFailed
        textFormat: Text.PlainText
        text: strings.t("actionError")
        wrapMode: Text.WordWrap
        color: Commons.Color.urgent
        font.family: Style.font.family
        font.pixelSize: Style.font.body
      }
    }
  }
}
