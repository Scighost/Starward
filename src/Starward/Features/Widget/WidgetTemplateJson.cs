namespace Starward.Features.Widget;

/// <summary>
/// Embedded Adaptive Card templates. Keeping them in code avoids shipping
/// JSON files that must stay in sync with the widget provider.
/// </summary>
internal static class WidgetTemplateJson
{

    public const string Card = """
{
  "type": "AdaptiveCard",
  "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
  "version": "1.6",
  "header": "{{header}}",
  "body": [
    {
      "type": "Image",
      "url": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNgYGBgAAAABQABeqhXUAAAAABJRU5ErkJggg==",
      "width": "1px",
      "height": "4px",
      "spacing": "none",
      "altText": "",
      "$when": "${$host.widgetSize != 'small'}"
    },
    {
      "type": "ColumnSet",
      "spacing": "none",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "$when": "${avatar != ''}",
          "items": [
            {
              "type": "Image",
              "url": "${avatar}",
              "width": "48px",
              "height": "48px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${nickname}",
              "size": "default",
              "spacing": "none",
              "weight": "bolder",
              "wrap": false,
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${region} Lv.${string(level)}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "RichTextBlock",
              "spacing": "none",
              "horizontalAlignment": "right",
              "inlines": [
                {
                  "type": "TextRun",
                  "text": "{{updatedPrefix}}",
                  "size": "small",
                  "isSubtle": true
                },
                {
                  "type": "TextRun",
                  "text": "${updatedAt}",
                  "size": "small",
                  "weight": "default",
                  "isSubtle": true
                }
              ]
            }
          ]
        }
      ],
      "$when": "${$host.widgetSize != 'small'}"
    },
    {
      "type": "ColumnSet",
      "spacing": "none",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "$when": "${avatar != ''}",
          "items": [
            {
              "type": "Image",
              "url": "${avatar}",
              "width": "32px",
              "height": "32px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${nickname}",
              "size": "default",
              "spacing": "none",
              "weight": "bolder",
              "wrap": false,
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${region} Lv.${string(level)}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "RichTextBlock",
              "spacing": "none",
              "horizontalAlignment": "right",
              "inlines": [
                {
                  "type": "TextRun",
                  "text": "{{updatedPrefix}}",
                  "size": "small",
                  "isSubtle": true
                },
                {
                  "type": "TextRun",
                  "text": "${updatedAt}",
                  "size": "small",
                  "weight": "default",
                  "isSubtle": true
                }
              ]
            }
          ]
        }
      ],
      "$when": "${$host.widgetSize == 'small'}"
    },
    {
      "type": "Container",
      "spacing": "medium",
      "items": [
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${isFull}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "20px",
                  "height": "20px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{fullyRecovered}}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "good",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${!isFull && refillDays > 0}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "20px",
                  "height": "20px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{refillPrefix}}${refillTime}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "default",
                  "isSubtle": true,
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "spacing": "none",
              "items": [
                {
                  "type": "TextBlock",
                  "text": " +${string(refillDays)}",
                  "size": "default",
                  "spacing": "none",
                  "color": "warning",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${!isFull && refillDays <= 0}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "20px",
                  "height": "20px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{refillPrefix}}${refillTime}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "default",
                  "isSubtle": true,
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        }
      ],
      "$when": "${$host.widgetSize != 'small'}"
    },
    {
      "type": "Container",
      "spacing": "default",
      "items": [
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${isFull}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "18px",
                  "height": "18px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{fullyRecovered}}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "good",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${!isFull && refillDays > 0}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "18px",
                  "height": "18px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{refillPrefix}}${refillTime}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "default",
                  "isSubtle": true,
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "spacing": "none",
              "items": [
                {
                  "type": "TextBlock",
                  "text": " +${string(refillDays)}",
                  "size": "default",
                  "spacing": "none",
                  "color": "warning",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "none",
          "$when": "${!isFull && refillDays <= 0}",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "Image",
                  "url": "${staminaIcon}",
                  "width": "18px",
                  "height": "18px",
                  "spacing": "none"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${string(stamina)}/${string(staminaMax)}",
                  "size": "large",
                  "spacing": "none",
                  "isSubtle": true,
                  "weight": "bolder",
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "{{refillPrefix}}${refillTime}",
                  "size": "medium",
                  "spacing": "none",
                  "color": "default",
                  "isSubtle": true,
                  "wrap": false,
                  "maxLines": 1
                }
              ]
            }
          ]
        }
      ],
      "$when": "${$host.widgetSize == 'small'}"
    },
    {
      "type": "ColumnSet",
      "spacing": "medium",
      "$when": "${$host.widgetSize != 'small' && note1Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note1Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note1Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note1Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note1Numeric, 'bolder', 'default')}",
              "color": "${note1Color}",
              "isSubtle": "${if(note1Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note2Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note2Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note2Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note2Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note2Numeric, 'bolder', 'default')}",
              "color": "${note2Color}",
              "isSubtle": "${if(note2Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note3Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note3Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note3Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note3Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note3Numeric, 'bolder', 'default')}",
              "color": "${note3Color}",
              "isSubtle": "${if(note3Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note4Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note4Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note4Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note4Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note4Numeric, 'bolder', 'default')}",
              "color": "${note4Color}",
              "isSubtle": "${if(note4Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note5Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note5Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note5Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note5Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note5Numeric, 'bolder', 'default')}",
              "color": "${note5Color}",
              "isSubtle": "${if(note5Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note6Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note6Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note6Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note6Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note6Numeric, 'bolder', 'default')}",
              "color": "${note6Color}",
              "isSubtle": "${if(note6Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "ColumnSet",
      "spacing": "default",
      "$when": "${$host.widgetSize != 'small' && note7Label != ''}",
      "columns": [
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "Image",
              "url": "${note7Icon}",
              "width": "16px",
              "height": "16px",
              "spacing": "none"
            }
          ]
        },
        {
          "type": "Column",
          "width": "stretch",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note7Label}",
              "size": "small",
              "spacing": "none",
              "isSubtle": true,
              "wrap": false,
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Column",
          "width": "auto",
          "verticalContentAlignment": "center",
          "items": [
            {
              "type": "TextBlock",
              "text": "${note7Value}",
              "size": "small",
              "spacing": "none",
              "weight": "${if(note7Numeric, 'bolder', 'default')}",
              "color": "${note7Color}",
              "isSubtle": "${if(note7Color == 'default', true, false)}",
              "wrap": false,
              "maxLines": 1
            }
          ]
        }
      ]
    },
    {
      "type": "Container",
      "spacing": "none",
      "height": "stretch",
      "items": []
    }
  ]
}
""";


    public const string Empty = """
{
  "type": "AdaptiveCard",
  "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
  "version": "1.6",
  "header": "{{header}}",
  "body": [
    {
      "type": "TextBlock",
      "text": "${title}",
      "size": "medium",
      "weight": "bolder",
      "wrap": true,
      "spacing": "none"
    },
    {
      "type": "TextBlock",
      "text": "${message}",
      "size": "small",
      "isSubtle": true,
      "wrap": true,
      "spacing": "small"
    }
  ]
}
""";


    public const string Setup = """
{
  "type": "AdaptiveCard",
  "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
  "version": "1.6",
  "header": "{{setupHeader}}",
  "body": [
    {
      "type": "Image",
      "url": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNgYGBgAAAABQABeqhXUAAAAABJRU5ErkJggg==",
      "width": "1px",
      "height": "8px",
      "spacing": "none",
      "altText": "",
      "$when": "${$host.widgetSize != 'small'}"
    },
    {
      "type": "Container",
      "spacing": "none",
      "$when": "${selectionStage == 'game'}",
      "items": [
        {
          "type": "TextBlock",
          "text": "{{chooseGame}}",
          "size": "medium",
          "spacing": "none",
          "weight": "bolder",
          "wrap": false,
          "maxLines": 1
        },
        {
          "type": "TextBlock",
          "text": "{{chooseGameHint}}",
          "size": "small",
          "spacing": "none",
          "isSubtle": true,
          "wrap": true,
          "maxLines": 2
        },
        {
          "type": "Input.ChoiceSet",
          "id": "game",
          "style": "compact",
          "placeholder": "{{chooseGame}}",
          "spacing": "small",
          "choices": [
            {
              "title": "{{gameGenshin}}",
              "value": "genshin"
            },
            {
              "title": "{{gameStarRail}}",
              "value": "starrail"
            },
            {
              "title": "{{gameZzz}}",
              "value": "zzz"
            }
          ]
        },
        {
          "type": "ActionSet",
          "spacing": "small",
          "actions": [
            {
              "type": "Action.Execute",
              "title": "{{next}}",
              "verb": "selectGame"
            }
          ]
        }
      ]
    },
    {
      "type": "Container",
      "spacing": "none",
      "$when": "${selectionStage == 'account'}",
      "items": [
        {
          "type": "TextBlock",
          "text": "{{chooseAccount}}",
          "size": "medium",
          "spacing": "none",
          "weight": "bolder",
          "wrap": false,
          "maxLines": 1
        },
        {
          "type": "TextBlock",
          "text": "{{currentGamePrefix}}${gameTitle}",
          "size": "small",
          "spacing": "none",
          "isSubtle": true,
          "wrap": true,
          "maxLines": 2
        },
        {
          "type": "TextBlock",
          "text": "{{noAccounts}}",
          "size": "small",
          "spacing": "none",
          "isSubtle": true,
          "wrap": true,
          "maxLines": 2,
          "$when": "${!hasAccounts}"
        },
        {
          "type": "Input.ChoiceSet",
          "id": "account",
          "style": "compact",
          "placeholder": "{{chooseAccount}}",
          "spacing": "small",
          "choices": [
            {
              "$data": "${accounts}",
              "title": "${label}",
              "value": "${uid}"
            }
          ],
          "$when": "${hasAccounts}"
        },
        {
          "type": "ActionSet",
          "spacing": "small",
          "actions": [
            {
              "type": "Action.Execute",
              "title": "{{confirm}}",
              "verb": "selectAccount"
            }
          ],
          "$when": "${hasAccounts}"
        },
        {
          "type": "ActionSet",
          "spacing": "small",
          "actions": [
            {
              "type": "Action.Execute",
              "title": "{{resetGame}}",
              "verb": "resetGame"
            }
          ]
        }
      ]
    },
    {
      "type": "Container",
      "spacing": "none",
      "height": "stretch",
      "items": []
    }
  ]
}
""";


    public const string Image = """
{
  "type": "AdaptiveCard",
  "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
  "version": "1.6",
  "header": null,
  "verticalContentAlignment": "top",
  "backgroundImage": {
    "url": "${cardImage}",
    "fillMode": "cover",
    "horizontalAlignment": "center",
    "verticalAlignment": "center"
  },
  "body": [
    {
      "type": "Container",
      "spacing": "none",
      "selectAction": {
        "type": "Action.Execute",
        "verb": "openBackgroundSettings"
      },
      "items": [
        {
          "type": "Image",
          "url": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNgYGBgAAAABQABeqhXUAAAAABJRU5ErkJggg==",
          "width": "1px",
          "height": "132px",
          "spacing": "none",
          "altText": ""
        }
      ]
    },
    {
      "type": "Container",
      "spacing": "none",
      "selectAction": {
        "type": "Action.Execute",
        "verb": "openGameRecord"
      },
      "items": [
        {
          "type": "Image",
          "url": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNgYGBgAAAABQABeqhXUAAAAABJRU5ErkJggg==",
          "width": "1px",
          "height": "164px",
          "spacing": "none",
          "altText": ""
        }
      ]
    }
  ]
}
""";

}
